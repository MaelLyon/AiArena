import { useEffect, useRef, useState } from "react";
import { formatClock, modelIcon, pixelIcon } from "../../arena";
import { FeedLine, feedPlayer, Table } from "./Stage";
import { playEffect, type Effect } from "../../sound";
import { tw } from "./i18n";
import { roleLabel, rolePortrait, type FeedEntry, type GameView, type SeatView } from "./view";

// Werewolf on the stream: the table, the vote tally, full-size cards for phases and deaths,
// and the feed column. The arena draws the top bar, the end screen and the ticker.

/** How long a phase or death card stays on screen, in real time. */
const CueMs = 3400;
/** How long a power announcement stays on screen. */
const PowerMs = 2800;
/** Announcements waiting their turn: beyond this, the oldest are dropped to keep up. */
const MaxQueued = 6;
/** Lines kept in the feed column. */
const FeedLines = 18;

/** One side of a power card: a picture, the player's name and their role. */
interface CueFigure {
  icon: string;
  name: string;
  /** Model behind the player, under the name. */
  model?: string;
  role?: string;
}

interface Cue {
  key: string;
  kind: "phase" | "death" | "power";
  title: string;
  subtitle?: string;
  night?: boolean;
  role?: string;
  icon?: string;
  /** Power: who acted and who it was done to. */
  who?: CueFigure[];
}

export function StreamScene({ view, showHidden, matchId, vertical = false }: {
  view: GameView;
  showHidden: boolean;
  matchId?: string;
  vertical?: boolean;
}) {
  const cue = useCues(view, matchId);
  useVoteKnock(view);
  // Vertical: the table as a square on top, the conversation under it.
  return (
    <div className={`s-body ${vertical ? "vertical" : ""}`}>
      <div className={`s-table ${view.phase === "day" && view.seats.some((s) => s.votesAgainst > 0) ? "voting" : ""} ${cue ? "cued" : ""}`}>
        <Table view={view} showHidden={showHidden} thoughts={showHidden} />
        <VotePanel view={view} />
        {cue && <CueCard key={cue.key} cue={cue} />}
      </div>
      <Feed view={view} showHidden={showHidden} />
    </div>
  );
}

/** Phase and discussion clock, in the stream's top bar. */
export function StreamStatus({ view }: { view: GameView }) {
  const discussion = view.discussion;
  const left = discussion ? Math.max(0, discussion.durationMs - (view.timeMs - discussion.startMs)) : undefined;
  const w = tw();
  return (
    <div className={`s-phase phase-${view.phase}`}>
      <span className="s-phase-name">
        {view.phase === "night" && w.feed.night(view.round)}
        {view.phase === "day" && w.feed.day(view.round)}
        {view.phase === "setup" && w.phase.dealing}
        {view.phase === "end" && w.phase.end}
      </span>
      {discussion && left !== undefined && (
        <>
          <span className="s-phase-what">{discussion.wolves ? w.phase.wolvesTalk : w.phase.debate}</span>
          <span className="s-clock">{formatClock(left)}</span>
          <span className="s-progress">
            <span style={{ width: `${(100 * left) / Math.max(1, discussion.durationMs)}%` }} />
          </span>
        </>
      )}
    </div>
  );
}

/**
 * Turns new phase and death entries into full-size cards, and role powers into announcements,
 * shown one after another; entries already shown on arrival are skipped.
 */
function useCues(view: GameView, matchId: string | undefined) {
  const [queue, setQueue] = useState<Cue[]>([]);
  const cue = queue[0];
  const seen = useRef<{ match?: string; count: number }>({ count: 0 });
  const feed = view.feed;
  // The ticking clock makes a new view object four times a second: only new feed entries matter.
  const latest = useRef(view);
  latest.current = view;

  useEffect(() => {
    if (seen.current.match !== matchId) {
      // A viewer joining mid-match does not get every past card at once.
      seen.current = { match: matchId, count: feed.length };
      return;
    }
    const fresh = feed.slice(seen.current.count);
    seen.current.count = feed.length;
    const cues = fresh.filter((e) => e.kind === "phase" || e.kind === "death" || e.power).map((e) => toCue(e, latest.current));
    if (cues.length === 0) return;
    // The card on screen stays; behind it, only the latest announcements wait.
    setQueue((old) => [...old.slice(0, 1), ...[...old.slice(1), ...cues].slice(-MaxQueued)]);
  }, [feed, matchId]);

  useEffect(() => {
    if (!cue) return;
    const effect = cueEffect(cue);
    if (effect) playEffect(effect);
    const timer = setTimeout(() => setQueue((old) => old.slice(1)), cue.kind === "power" ? PowerMs : CueMs);
    return () => clearTimeout(timer);
  }, [cue]);
  return cue;
}

/** The effect heard with a card (silent off the stream page). */
function cueEffect(cue: Cue): Effect | undefined {
  if (cue.kind === "death") return "death";
  if (cue.kind === "phase") return cue.night ? "night" : cue.subtitle ? "day" : undefined;
  return cue.role === "Werewolf" ? "wolf" : cue.role === "Doctor" ? "protect" : "power";
}

/** A knock on wood as votes come in: once for votes that land together. */
function useVoteKnock(view: GameView) {
  const votes = view.phase === "day" ? view.seats.reduce((sum, s) => sum + s.votesAgainst, 0) : 0;
  const before = useRef(votes);
  useEffect(() => {
    if (votes > before.current) playEffect("vote");
    before.current = votes;
  }, [votes]);
}

function toCue(entry: FeedEntry, view: GameView): Cue {
  const w = tw();
  if (entry.power && entry.kind !== "death") {
    const target = entry.target !== undefined ? view.seats[entry.target] : undefined;
    const actor = entry.actor !== undefined ? view.seats[entry.actor] : undefined;
    const who: CueFigure[] = [];
    // The role acting: its player when known, else the role itself (the wolves act together).
    const portrait = rolePortrait(entry.power);
    if (actor) who.push({ icon: modelIcon(actor.model), name: actor.player, model: actor.name, role: entry.power });
    else if (portrait) who.push({ icon: portrait, name: roleLabel(entry.power), role: entry.power });
    if (target && target !== actor) who.push({ icon: modelIcon(target.model), name: target.player, model: target.name, role: target.role });
    return {
      key: entry.key + "w",
      kind: "power",
      title: roleLabel(entry.power),
      subtitle: entry.text,
      role: entry.power,
      night: entry.night ?? view.phase === "night",
      who,
    };
  }
  if (entry.kind === "death") {
    const seat = entry.target !== undefined ? view.seats[entry.target] : undefined;
    return {
      key: entry.key + "d",
      kind: "death",
      title: seat ? seat.player : "",
      subtitle: `${seat ? `${seat.name} · ` : ""}${entry.note === "night" ? w.stream.devouredAtNight : w.stream.eliminatedByVillage}`,
      role: entry.role,
      icon: seat ? modelIcon(seat.model) : undefined,
    };
  }
  const night = entry.note === "night";
  return {
    key: entry.key + "p",
    kind: "phase",
    title: entry.text,
    subtitle: entry.note === "start" ? undefined : night ? w.stream.villageSleeps : w.stream.villageWakes,
    night,
  };
}

/**
 * "Catch up", over the feed: where the match stands for a spectator who just arrived. Changes
 * with the phase, the deaths and the votes only, so the scene redraws rarely.
 */
function Brief({ view, showHidden }: { view: GameView; showHidden: boolean }) {
  const w = tw().stream;
  if (view.phase === "setup" || view.phase === "end") return null;
  const alive = view.seats.filter((s) => s.alive);
  const dead = view.seats.filter((s) => !s.alive);
  // Known to every spectator: the dealt werewolves, less those whose role a death revealed.
  const wolves = showHidden
    ? alive.filter((s) => s.role === "Werewolf").length
    : view.werewolves !== undefined
      ? view.werewolves - dead.filter((s) => s.role === "Werewolf").length
      : undefined;
  const tally = (s: SeatView) => s.votesAgainst + (s.crowMarked ? 2 : 0);
  const leader = view.phase === "day" ? [...view.seats].filter((s) => s.votesAgainst > 0).sort((a, b) => tally(b) - tally(a))[0] : undefined;
  const now = leader
    ? w.briefVote(leader.player, tally(leader))
    : view.phase === "night"
      ? view.discussion?.wolves
        ? w.briefWolvesTalk(view.round)
        : w.briefNight(view.round)
      : view.election
        ? w.briefElection
        : w.briefDay(view.round);
  const last = view.lastEliminated ? view.seats[view.lastEliminated.seat] : undefined;
  return (
    <div className="s-brief">
      <div className="s-brief-title">{w.brief}</div>
      <div className="s-brief-now">{now}</div>
      <div>{w.briefAlive(alive.length, wolves)}</div>
      <div>
        {dead.length === 0
          ? w.briefNoDead
          : (
            <>
              {w.briefDead}
              {dead.map((s, i) => (
                <span key={s.seat}>
                  {i > 0 && ", "}
                  <b>{s.player}</b>
                  {s.roleRevealed && s.role && <span className={`s-brief-role role-${s.role}`}> {roleLabel(s.role)}</span>}
                </span>
              ))}
            </>
          )}
      </div>
      {last && !leader && <div>{w.briefLastOut(last.player, view.lastEliminated?.votes)}</div>}
      <div className="s-brief-goal">{w.briefGoal}</div>
    </div>
  );
}

function Feed({ view, showHidden }: { view: GameView; showHidden: boolean }) {
  // Thoughts appear as bubbles on the table: the column keeps what is said and done.
  const lines = view.feed.filter((e) => e.kind !== "thought").slice(-FeedLines);
  const who = feedPlayer(view);
  return (
    <aside className="s-feed">
      <Brief view={view} showHidden={showHidden} />
      <div className="s-feed-lines">
        {lines.map((entry) => (
          <FeedLine key={entry.key + entry.kind} entry={entry} who={who} />
        ))}
      </div>
    </aside>
  );
}

/** Running tally while the village votes; the Crow's two votes count once the vote has begun. */
function VotePanel({ view }: { view: GameView }) {
  const started = view.seats.some((s) => s.votesAgainst > 0);
  const tally = (s: SeatView) => s.votesAgainst + (s.crowMarked ? 2 : 0);
  const targets = view.seats.filter((s) => tally(s) > 0).sort((a, b) => tally(b) - tally(a)).slice(0, 5);
  if (view.phase !== "day" || !started) return null;
  const voters = view.seats.filter((s) => s.alive).length;
  return (
    <div className="s-votes">
      <div className="s-votes-title">
        <img className="pixel" src={pixelIcon("vote")} alt="" />
        {tw().stream.villageVote}
      </div>
      {targets.map((s) => (
        <div key={s.seat} className="s-vote-row">
          <img className="pixel s-vote-avatar" src={modelIcon(s.model)} alt="" />
          <span className="s-vote-name">{s.player}</span>
          <span className="s-vote-bar">
            <span style={{ width: `${(100 * tally(s)) / Math.max(1, voters)}%` }} />
          </span>
          <span className="s-vote-count">{tally(s)}</span>
        </div>
      ))}
    </div>
  );
}

function CueCard({ cue }: { cue: Cue }) {
  return (
    <div className={`s-cue ${cue.kind} ${cue.night ? "night" : "day"}`}>
      <div className="s-cue-inner">
        {cue.kind === "power" && (
          <div className="s-cue-portraits">
            {cue.role && rolePortrait(cue.role) && <img className={`pixel s-cue-power-role role-${cue.role}`} src={rolePortrait(cue.role)} alt="" />}
            {cue.who?.map((f, i) => (
              <div key={i} className="s-cue-figure-wrap">
                {i > 0 && <span className="s-cue-arrow">➜</span>}
                <div className="s-cue-figure">
                  <img className={`pixel s-cue-avatar ${f.role ? `role-${f.role}` : ""}`} src={f.icon} alt="" />
                  <div className="s-cue-name">{f.name}</div>
                  {f.model && <div className="s-cue-model">{f.model}</div>}
                  {f.role && <div className={`s-cue-role small role-${f.role}`}>{roleLabel(f.role)}</div>}
                </div>
              </div>
            ))}
          </div>
        )}
        {cue.kind === "death" && (
          <div className="s-cue-portraits">
            {cue.icon && <img className="pixel s-cue-avatar" src={cue.icon} alt="" />}
            <img className="pixel s-cue-skull" src={pixelIcon("death")} alt="" />
            {cue.role && rolePortrait(cue.role) && <img className={`pixel s-cue-avatar role-${cue.role}`} src={rolePortrait(cue.role)} alt="" />}
          </div>
        )}
        <div className="s-cue-title">{cue.title}</div>
        {cue.subtitle && <div className="s-cue-subtitle">{cue.subtitle}</div>}
        {cue.role && cue.kind !== "power" && <div className={`s-cue-role role-${cue.role}`}>{roleLabel(cue.role)}</div>}
      </div>
    </div>
  );
}
