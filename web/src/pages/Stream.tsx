import { useEffect, useMemo, useRef, useState } from "react";
import { api, useChannel, useResource, useTickingView, type LiveChannel } from "../api";
import { modelColor, modelIcon, seatColor, seatLabels, shortModel, slotWhen } from "../arena";
import { ModelChip } from "../components/Common";
import { gameModule, type GameModule } from "../games";
import type { BaseView } from "../games/types";
import type { BettorStats, FollowersInfo, LiveSlotInfo, MatchSummary, ModelStats, RecentWin, TimelineSeat } from "../types";
import { forceLang, t, useLang } from "../i18n";
import { playEffect, useMusic, type Music } from "../sound";
import "../stream.css";
// Broadcast view for Twitch: a fixed 1920x1080 scene, scaled to the window, to capture
// with an OBS browser source. Options in the hash: #/stream?hidden=0 hides the roles and
// the players' thoughts (shown by default: viewers enjoy knowing who lies); ?lang=en fixes
// the language, which otherwise follows the match on air, then the channel's.
// ?sound=0 mutes the music and the effects, whose volumes are set in the administration.
// ?layout=vertical draws a 1080x1920 scene for phones (Twitch's vertical video).

export const Width = 1920;
export const Height = 1080;

/** Scene size: 16:9 by default, 9:16 when vertical. */
export const sceneSize = (vertical: boolean) => (vertical ? { width: Height, height: Width } : { width: Width, height: Height });

export function Stream({ query }: { query: URLSearchParams }) {
  const showHidden = query.get("hidden") !== "0";
  const channel = useChannel();
  const stream = useStream(channel, showHidden, query.get("lang"));
  const vertical = query.get("layout") === "vertical";
  useStreamSound(channel, stream, query.get("sound") !== "0");
  const scale = useScale(vertical);
  return (
    <div className="stream-viewport">
      <StreamFrame channel={channel} stream={stream} showHidden={showHidden} scale={scale} vertical={vertical} />
    </div>
  );
}

/** The music follows the match; its end is heard once, on arrival at the end screen. */
function useStreamSound(channel: LiveChannel, { info, game, view }: StreamState, on: boolean) {
  const live = channel.status === "Live" && game && view;
  const music: Music = (live && game.streamMusic?.(view)) || "interlude";
  useMusic(music, on ? info.data?.sound : undefined);
  const wasLive = useRef(false);
  useEffect(() => {
    const ended = wasLive.current && channel.status === "Intermission";
    wasLive.current = channel.status === "Live";
    const effect = ended ? gameModule(channel.result?.gameType)?.outcomeEffect?.(channel.result?.outcome) : undefined;
    if (effect) playEffect(effect);
  }, [channel.status, channel.result]);
}

export type StreamState = ReturnType<typeof useStream>;

/**
 * What the stream shows of a channel: the game on air and its view, the schedule and the
 * leaderboard. Also fixes the language: the one asked, else the match's, else the channel's.
 */
export function useStream(channel: LiveChannel, showHidden: boolean, lang?: string | null) {
  const info = useResource(api.channel, [channel.version], 30000);
  const stats = useResource(() => api.stats({ ranked: "true" }), [channel.version], 120000);
  // Read again at each match start and end: a bet is settled when a match ends.
  const bettors = useResource(() => api.bettors({ limit: "8" }), [channel.version], 600000);
  const wins = useResource(() => api.recentWins(10), [channel.version], 300000);
  // New followers are thanked within a minute.
  const followers = useResource(api.followers, [], 60000);
  const slot = useResource(api.liveSlot, [channel.version], 300000);
  // Applied before the texts below are written.
  forceLang(lang ?? channel.match?.seats[0]?.language ?? channel.result?.seats[0]?.language ?? info.data?.language);
  const current = useLang();
  // Leaving the stream gives the site back its own language.
  useEffect(() => () => forceLang(undefined), []);

  // The game on air draws the scene; the arena draws the frame around it.
  const game = gameModule(channel.match?.gameType ?? channel.result?.gameType);
  const folded = useMemo(
    () => (channel.match && game ? game.fold(game.initialView(channel.match.seats), channel.items, showHidden) : undefined),
    [channel.match, channel.items, showHidden, current, game],
  );
  const view = useTickingView(folded, channel.status === "Live");
  return { info, stats, bettors, wins, followers, slot, game, view };
}

/** How long the end screen stays before the bettors' leaderboard takes the rest of the intermission (20 s by default). */
const BettorsAfterMs = 8000;

/** True once `ms` have passed since `key` last changed: one timer, nothing runs in a loop. */
function useAfter(key: unknown, ms: number, active: boolean) {
  const [done, setDone] = useState(false);
  useEffect(() => {
    setDone(false);
    if (!active) return;
    const timer = setTimeout(() => setDone(true), ms);
    return () => clearTimeout(timer);
  }, [key, active, ms]);
  return done;
}

/** The scene (1920x1080, or 1080x1920 when vertical), scaled. */
export function StreamFrame({ channel, stream, showHidden, scale, vertical = false, className = "" }: {
  channel: LiveChannel;
  stream: StreamState;
  showHidden: boolean;
  scale: number;
  vertical?: boolean;
  className?: string;
}) {
  const { info, stats, bettors, wins, followers, slot, game, view } = stream;
  // Announced while the channel shows reruns or waits: not during the slot's own matches.
  const nextLive = slot.data && !slot.data.onNow ? slot.data : undefined;
  const live = channel.status === "Live" && view && game;
  const size = sceneSize(vertical);
  // Some intermissions (Broadcast:BettorsEvery) end on the bettors' leaderboard, when there is one.
  const topBettors = bettors.data?.bettors ?? [];
  const wantsBettors = channel.status === "Intermission" && !!info.data?.now.bettors && topBettors.length > 0;
  const showBettors = useAfter(channel.version, BettorsAfterMs, wantsBettors) && wantsBettors;
  return (
    <div className={`stream ${vertical ? "vertical" : ""} ${className}`} style={{ ...size, transform: `scale(${scale})` }}>
      <TopBar channel={channel} view={view} game={game} followers={followers.data} />
      {live ? (
        <game.StreamScene view={view} showHidden={showHidden} matchId={channel.match?.matchId} vertical={vertical} />
      ) : showBettors ? (
        <BettorsScreen bettors={topBettors} next={info.data?.upcoming[0]} slot={nextLive} />
      ) : channel.status === "Intermission" && channel.result ? (
        <EndScreen
          game={game}
          seats={channel.result.seats}
          outcome={channel.result.outcome}
          reason={channel.result.reason}
          next={info.data?.upcoming[0]}
          slot={nextLive}
        />
      ) : (
        <IdleScreen next={info.data?.upcoming[0]} slot={nextLive} />
      )}
      <Ticker
        upcoming={info.data?.upcoming ?? []}
        models={stats.data?.models ?? []}
        wins={wins.data ?? []}
        followers={followers.data}
        slot={channel.isReplay || channel.status !== "Live" ? nextLive : undefined}
      />
    </div>
  );
}

/** Fits the scene in the window. */
function useScale(vertical: boolean) {
  const { width, height } = sceneSize(vertical);
  const compute = () => Math.min(innerWidth / width, innerHeight / height);
  const [scale, setScale] = useState(compute);
  useEffect(() => {
    const onResize = () => setScale(compute());
    addEventListener("resize", onResize);
    return () => removeEventListener("resize", onResize);
  }, [vertical]);
  return scale;
}

/** The followers goal, in the top bar: how many of how many, and a bar. */
function FollowGoal({ followers }: { followers?: FollowersInfo }) {
  if (followers?.total == null) return null;
  return (
    <div className="s-goal" title={t().stream.followGoal}>
      <span className="s-goal-label">{t().stream.followGoal}</span>
      <span className="s-goal-bar">
        <span style={{ width: `${Math.min(100, (100 * followers.total) / Math.max(1, followers.goal))}%` }} />
      </span>
      <span>
        <b>{followers.total}</b>/{followers.goal}
      </span>
    </div>
  );
}

function TopBar({ channel, view, game, followers }: { channel: LiveChannel; view?: BaseView; game?: GameModule; followers?: FollowersInfo }) {
  const match = channel.match;
  const live = channel.status === "Live";
  return (
    <header className="s-top">
      <div className="s-logo">
        AI <span>Arena</span>
      </div>
      <span className={`s-badge ${live && !channel.isReplay ? "on-air" : ""}`}>
        {live ? (channel.isReplay ? t().badge.replay : t().badge.live) : channel.status === "Intermission" ? t().badge.intermission : t().badge.offAir}
      </span>
      {match && (
        <div className="s-match">
          <b>{game?.name() ?? match.gameType}</b> · {t().matchLower(match.number)} · {match.ranked ? t().ranked : t().free} · {t().players(match.seats.length)}
        </div>
      )}
      <span className="spacer" />
      <FollowGoal followers={followers} />
      {live && view && game && <game.StreamStatus view={view} />}
    </header>
  );
}

function EndScreen({ game, seats, outcome, reason, next, slot }: {
  game?: GameModule;
  seats: TimelineSeat[];
  outcome?: string;
  reason?: string;
  next?: MatchSummary;
  slot?: LiveSlotInfo;
}) {
  const labels = seatLabels(seats);
  const icon = game?.outcomeIcon?.(outcome);
  return (
    <div className={`s-screen s-end outcome-${outcome}`}>
      <div className="s-end-title">
        {icon && <img className="pixel s-end-icon" src={icon} alt="" />}
        {game?.outcomeLabel(outcome) ?? t().stream.gameOver}
      </div>
      <div className="s-end-reason">{game ? game.reasonLabel(reason) : reason}</div>
      <div className="s-cards">
        {seats.map((s, i) => (
          <div key={s.seat} className={`s-card ${s.won ? "won" : ""}`} style={{ ["--model" as string]: modelColor(s.model), ["--seat" as string]: seatColor(s.seat) }}>
            {s.won && <div className="s-card-crown">★</div>}
            <div className="s-card-avatar">
              <img className="pixel" src={modelIcon(s.model)} alt="" />
              {s.role && game?.roleArt?.(s.role) && <img className={`pixel s-card-role role-${s.role}`} src={game.roleArt(s.role)} alt="" />}
            </div>
            <div className="s-card-name">{s.name}</div>
            <div className="s-card-model">{labels[i]}</div>
            {s.role && <div className={`role role-${s.role}`}>{game ? game.roleLabel(s.role) : s.role}</div>}
            <div className="s-card-traits">
              {s.personality} · {s.memory}
            </div>
          </div>
        ))}
      </div>
      {next && <NextUp match={next} />}
      {slot && <LiveNext slot={slot} />}
    </div>
  );
}

/** The next live slot, under the next match: when new matches play live. */
function LiveNext({ slot }: { slot: LiveSlotInfo }) {
  const s = t().stream;
  return (
    <div className="s-live-next">
      <span className="s-next-label">{s.nextLive}</span>
      <b>{slot.title}</b>
      <span>{s.liveLine(slotWhen(slot.start, slot.timeZone), slot.matches)}</span>
    </div>
  );
}

function BettorsScreen({ bettors, next, slot }: { bettors: BettorStats[]; next?: MatchSummary; slot?: LiveSlotInfo }) {
  const s = t().stream;
  const points = (n: number) => s.points(n.toLocaleString(t().locale));
  return (
    <div className="s-screen s-bettors">
      <div className="s-end-title">{s.bettorsTitle}</div>
      <div className="s-end-reason">{s.bettorsHint}</div>
      <ol className="s-bettors-list">
        {bettors.slice(0, 8).map((b, i) => (
          <li key={b.login} className={i < 3 ? `podium p${i + 1}` : ""}>
            <span className="s-bettor-rank">{i + 1}</span>
            <span className="s-bettor-name">{b.name}</span>
            <span className="s-bettor-bets">
              {b.wins}/{b.bets}
            </span>
            <span className={`s-bettor-net ${b.net >= 0 ? "gain" : "loss"}`}>
              {b.net > 0 ? "+" : ""}
              {points(b.net)}
            </span>
          </li>
        ))}
      </ol>
      <div className="s-bettors-site">{s.bettorsSite}</div>
      {next && <NextUp match={next} />}
      {slot && <LiveNext slot={slot} />}
    </div>
  );
}

function IdleScreen({ next, slot }: { next?: MatchSummary; slot?: LiveSlotInfo }) {
  return (
    <div className="s-screen s-idle">
      <div className="s-idle-moon" />
      <div className="s-end-title">AI Arena</div>
      <div className="s-end-reason">{t().stream.idle}</div>
      {next && <NextUp match={next} />}
      {slot && <LiveNext slot={slot} />}
    </div>
  );
}

function NextUp({ match }: { match: MatchSummary }) {
  const models = [...new Set(match.models)];
  return (
    <div className="s-next">
      <span className="s-next-label">{t().stream.nextMatch}</span>
      <b>#{match.number}</b>
      <span>{match.ranked ? t().ranked : t().free}</span>
      <span>{t().players(match.players)}</span>
      {models.map((m) => (
        <ModelChip key={m} model={m} />
      ))}
    </div>
  );
}

/** Every `ms`, the next index in `count`: a step, not a continuous scroll, so the scene redraws only then. */
function useRotation(count: number, ms: number) {
  const [index, setIndex] = useState(0);
  useEffect(() => {
    setIndex(0);
    if (count < 2) return;
    const timer = setInterval(() => setIndex((i) => (i + 1) % count), ms);
    return () => clearInterval(timer);
  }, [count, ms]);
  return count ? index % count : 0;
}

/** New followers are thanked for this long. */
const ThankMs = 30 * 60 * 1000;

function Ticker({ upcoming, models, wins, followers, slot }: {
  upcoming: MatchSummary[];
  models: ModelStats[];
  wins: RecentWin[];
  followers?: FollowersInfo;
  slot?: LiveSlotInfo;
}) {
  const s = t().stream;
  // One message at a time: the next live slot, thanks to the newest followers, then the latest wins.
  const messages = [
    ...(slot ? [{ key: `l-${slot.start}`, label: s.nextLive, text: s.liveLine(slotWhen(slot.start, slot.timeZone), slot.matches), kind: "live" }] : []),
    ...(followers?.recent ?? [])
      .filter((f) => Date.now() - Date.parse(f.at) < ThankMs)
      .map((f) => ({ key: `f-${f.name}-${f.at}`, label: s.thanks, text: s.newFollower(f.name), kind: "follow" })),
    ...wins.map((w) => ({
      key: `w-${w.name}-${w.settledAt}`,
      label: s.recentWins,
      text: s.recentWin(w.name, (w.pointsWon - w.pointsUsed).toLocaleString(t().locale), w.matchNumber),
      kind: "win",
    })),
  ];
  const message = messages[useRotation(messages.length, 6000)];
  const top = [...models].filter((m) => m.games > 0).sort((a, b) => b.winRate - a.winRate).slice(0, message ? 3 : 4);
  return (
    <footer className="s-ticker">
      <div className="s-ticker-block">
        <span className="s-ticker-label">{t().stream.upNext}</span>
        {upcoming.slice(0, message ? 2 : 3).map((m) => (
          <span key={m.id} className="s-ticker-item">
            #{m.number} · {t().players(m.players)} · {[...new Set(m.models)].map(shortModel).join(", ")}
          </span>
        ))}
        {upcoming.length === 0 && <span className="s-ticker-item">{t().stream.preparing}</span>}
      </div>
      <div className="s-ticker-block">
        <span className="s-ticker-label">{t().stream.ranking}</span>
        {top.map((m, i) => (
          <span key={m.model} className="s-ticker-item">
            <b>{i + 1}.</b> <span className="s-dot" style={{ background: modelColor(m.model) }} /> {shortModel(m.model)} {Math.round(m.winRate * 100)} %
          </span>
        ))}
        {top.length === 0 && <span className="s-ticker-item">{t().stream.noRanked}</span>}
      </div>
      {message && (
        <div className="s-ticker-block s-ticker-wins">
          <span className="s-ticker-label">{message.label}</span>
          {/* The key replays the fade-in at each step only. */}
          <span key={message.key} className={`s-ticker-item s-ticker-win ${message.kind}`}>
            {message.text}
          </span>
        </div>
      )}

    </footer>
  );
}
