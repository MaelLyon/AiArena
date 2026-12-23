import { useEffect, useMemo, useState } from "react";
import { api, useResource } from "../api";
import { HiddenToggle, Lineup } from "../components/Common";
import { formatClock, playedWhen } from "../arena";
import { copyText } from "../clipboard";
import { gameModule, type GameModule } from "../games";
import { t, useLang } from "../i18n";
import type { MatchTimeline } from "../types";
import { NewScenarioButton } from "./AdminEvals";

/** Silences longer than this are skipped, as on the channel. */
const MaxGapMs = 6000;
const TickMs = 100;

/** `action`: index of a decision to open at, paused, with the hidden information shown. */
export function Replay({ id, action }: { id: string; action?: string }) {
  useLang();
  const { data: timeline, error } = useResource(() => api.timeline(id), [id]);
  if (error) return <div className="page empty">{t().replay.notFound(error)}</div>;
  if (!timeline) return <div className="page empty">{t().replay.loading}</div>;
  const game = gameModule(timeline.gameType);
  if (!game) return <div className="page empty">{t().unknownGame(timeline.gameType)}</div>;
  return <Player key={action} timeline={timeline} game={game} action={action === undefined ? undefined : Number(action)} />;
}

function Player({ timeline, game, action }: { timeline: MatchTimeline; game: GameModule; action?: number }) {
  const lang = useLang();
  const r = t().replay;
  // A decision to look at: the replay stops right after it, thoughts shown.
  const target = action === undefined ? undefined : timeline.items.find((i) => i.decision?.index === action);
  const [cursor, setCursor] = useState(target?.timeMs ?? 0);
  const [playing, setPlaying] = useState(!target);
  const [speed, setSpeed] = useState(1);
  const [showHidden, setShowHidden] = useState(!!target);
  const items = timeline.items;
  const end = timeline.durationMs;

  useEffect(() => {
    if (!playing) return;
    const timer = setInterval(() => {
      setCursor((c) => {
        let next = c + TickMs * speed;
        const upcoming = items.find((i) => i.timeMs > c);
        if (upcoming && upcoming.timeMs - c > MaxGapMs) next = Math.max(next, upcoming.timeMs - MaxGapMs);
        if (next >= end) setPlaying(false);
        return Math.min(next, end);
      });
    }, TickMs);
    return () => clearInterval(timer);
  }, [playing, speed, items, end]);

  const shown = useMemo(() => {
    let count = 0;
    while (count < items.length && items[count].timeMs <= cursor) count++;
    return items.slice(0, count);
  }, [items, cursor]);
  const view = useMemo(() => game.fold(game.initialView(timeline.seats), shown, showHidden), [game, timeline.seats, shown, showHidden, lang]);

  const chapters = useMemo(() => game.chapters(items), [game, items, lang]);
  const finished = cursor >= end;

  return (
    <div className="page replay">
      <div className="toolbar">
        <a href="#/replays">{r.back}</a>
        <span>
          {t().match(timeline.number)} · {timeline.playedAt && `${playedWhen(timeline.playedAt)} · `}
          {timeline.ranked ? t().ranked : t().free} · {t().players(timeline.seats.length)} ·{" "}
          {timeline.costUsd.toFixed(4)} USD
        </span>
        <span className="spacer" />
        <ShareButton id={timeline.matchId} />
        <HiddenToggle value={showHidden} onChange={setShowHidden} />
      </div>

      <div className="controls">
        <button onClick={() => (finished ? (setCursor(0), setPlaying(true)) : setPlaying(!playing))}>
          {finished ? r.again : playing ? r.pause : r.play}
        </button>
        <input
          type="range"
          min={0}
          max={end}
          step={100}
          value={cursor}
          onChange={(e) => setCursor(Number(e.target.value))}
          aria-label={r.position}
        />
        <span className="time">
          {formatClock(cursor)} / {formatClock(end)}
        </span>
        <select value={speed} onChange={(e) => setSpeed(Number(e.target.value))} aria-label={r.speed}>
          {[0.5, 1, 2, 4, 8].map((s) => (
            <option key={s} value={s}>
              ×{s}
            </option>
          ))}
        </select>
      </div>
      <div className="chapters">
        {chapters.map((c) => (
          <button key={c.timeMs} className={cursor >= c.timeMs ? "passed" : ""} onClick={() => setCursor(c.timeMs)}>
            {c.label}
          </button>
        ))}
        <button onClick={() => (setCursor(end), setPlaying(false))}>{r.result}</button>
      </div>

      {target?.decision && (
        <div className="focus-decision">
          <strong>
            {r.decision(target.decision.index)} · {timeline.seats[target.decision.actor]?.name}
          </strong>{" "}
          <code>{target.decision.kind}</code>
          {target.decision.target != null && <> → {timeline.seats[target.decision.target]?.name}</>}
          {target.decision.text && <q>{target.decision.text}</q>}
          {target.decision.thought && <p className="muted">{target.decision.thought}</p>}
          <NewScenarioButton matchId={timeline.matchId} action={target.decision.index} />
        </div>
      )}

      <game.Stage view={view} showHidden={showHidden} />

      {finished && (
        <div className="result-panel">
          <h2>{game.outcomeLabel(timeline.outcome)}</h2>
          <p>{game.reasonLabel(timeline.reason)}</p>
          <Lineup seats={timeline.seats} game={game} />
          {game.Stats && <game.Stats timeline={timeline} />}
        </div>
      )}
    </div>
  );
}

/** Copies the replay's share link: /r/{id} carries the preview tags that "#" links cannot. */
function ShareButton({ id }: { id: string }) {
  const [copied, setCopied] = useState(false);
  const r = t().replay;
  const share = async () => {
    const url = `${location.origin}/r/${id}`;
    try {
      if (navigator.share) await navigator.share({ url, title: document.title });
      else if (await copyText(url)) {
        setCopied(true);
        setTimeout(() => setCopied(false), 2000);
      } else window.prompt(r.share, url);
    } catch {
      // Closed share sheet: nothing to do.
    }
  };
  return <button onClick={share}>{copied ? r.copied : r.share}</button>;
}
