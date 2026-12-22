import { useEffect, useMemo, useRef } from "react";
import { formatClock, modelColor, modelIcon, pixelIcon, seatColor } from "../../arena";
import { useLang } from "../../i18n";
import { tw } from "./i18n";
import { outcomeLabel, roleLabel, rolePortrait, type FeedEntry, type GameView, type SeatView } from "./view";

/** How long a speech bubble stays above a player, in virtual time. */
export const BubbleMs = 9000;

export function Stage({ view, showHidden }: { view: GameView; showHidden: boolean }) {
  return (
    <div className="stage">
      <Table view={view} showHidden={showHidden} />
      <Feed view={view} />
    </div>
  );
}

/** The table. `thoughts` shows each player's latest reasoning as a bubble (stream view). */
export function Table({ view, showHidden, thoughts = false }: { view: GameView; showHidden: boolean; thoughts?: boolean }) {
  useLang();
  const count = view.seats.length;
  // Many players: smaller seats, drawn closer to the middle, so none leaves the table.
  const crowded = count > 9;
  const [rx, ry] = crowded ? [41, 35] : [40, 38];
  const discussion = view.discussion;
  const left = discussion ? Math.max(0, discussion.durationMs - (view.timeMs - discussion.startMs)) : undefined;
  // Only the latest messages get a bubble: more would cover each other and the table.
  const recent = (pick: (s: SeatView) => { timeMs: number } | undefined, max: number) =>
    new Set(
      view.seats
        .filter((s) => {
          const m = pick(s);
          return m !== undefined && view.timeMs - m.timeMs < BubbleMs;
        })
        .sort((a, b) => pick(b)!.timeMs - pick(a)!.timeMs)
        .slice(0, max)
        .map((s) => s.seat),
    );
  const talkers = recent((s) => s.lastMessage, 2);
  const thinkers = thoughts ? recent((s) => (s.alive ? s.lastThought : undefined), 1) : new Set<number>();

  return (
    <div className={`table phase-${view.phase} ${crowded ? "crowded" : ""}`}>
      <div className="sky" />
      <div className="table-center">
        <div className="phase-name">
          {view.phase === "night" && tw().chapters.night(view.round)}
          {view.phase === "day" && tw().chapters.day(view.round)}
          {view.phase === "setup" && tw().phase.dealing}
          {view.phase === "end" && (outcomeLabel(view.outcome) ?? tw().phase.endShort)}
        </div>
        {discussion && left !== undefined && (
          <div className="phase-clock">
            {discussion.wolves ? tw().phase.wolvesTalk : tw().phase.debate} · {formatClock(left)}
          </div>
        )}
        {view.phase === "end" && view.reason && <div className="phase-clock">{view.reason}</div>}
        <div className="phase-time">{formatClock(view.timeMs)}</div>
      </div>
      {view.seats.map((seat) => {
        const angle = (seat.seat / count) * 2 * Math.PI - Math.PI / 2;
        const style = { left: `${50 + rx * Math.cos(angle)}%`, top: `${50 + ry * Math.sin(angle)}%` };
        // Bubbles point toward the middle of the table: players on the far sides speak
        // sideways, the top half below its avatar, the bottom half above.
        const cos = Math.cos(angle);
        const side = cos > 0.9 ? "left" : cos < -0.9 ? "right" : Math.sin(angle) < 0 ? "below" : "above";
        // Diagonal players: the bubble leans toward the middle, away from the side neighbour.
        const lean = side === "left" || side === "right" ? "" : cos < -0.2 ? "lean-right" : cos > 0.2 ? "lean-left" : "";
        return (
          <Seat
            key={seat.seat}
            seat={seat}
            showHidden={showHidden}
            showBubble={talkers.has(seat.seat)}
            showThought={thinkers.has(seat.seat)}
            style={style}
            side={side}
            lean={lean}
          />
        );
      })}
    </div>
  );
}

function Seat({ seat, showHidden, showBubble, showThought, style, side, lean }: {
  seat: SeatView;
  showHidden: boolean;
  showBubble: boolean;
  showThought: boolean;
  style: React.CSSProperties;
  side: "left" | "right" | "below" | "above";
  lean: string;
}) {
  const bubble = showBubble ? seat.lastMessage : undefined;
  // A thought is shown until the player's next message, at most BubbleMs.
  const thought = showThought && (!bubble || bubble.timeMs < seat.lastThought!.timeMs) ? seat.lastThought : undefined;
  const role = seat.role && (seat.roleRevealed || showHidden) ? seat.role : undefined;
  const speaking = !!bubble || (seat.typing && seat.alive);
  return (
    <div
      data-seat={seat.seat}
      className={`seat ${seat.alive ? "" : "dead"} ${seat.won ? "won" : ""} speaks-${side} ${lean} ${speaking ? "speaking" : ""}`}
      style={{ ...style, zIndex: bubble || thought ? 3 : 1, ["--model" as string]: modelColor(seat.model), ["--seat" as string]: seatColor(seat.seat) }}
    >
      {bubble && !thought && (
        <div key={bubble.timeMs} className={`bubble ${bubble.wolf ? "wolf" : ""}`}>
          <span className="bubble-who">{seat.player}</span>
          {bubble.text}
        </div>
      )}
      {thought && (
        <div key={`t${thought.timeMs}`} className="bubble thought">
          <span className="bubble-who">
            {seat.player} · {tw().table.thought}
          </span>
          {thought.text}
        </div>
      )}
      {seat.typing && !bubble && !thought && <div className="bubble typing">•••</div>}
      <div className="avatar" title={`${seat.model} · ${seat.personality} · ${tw().table.memory(seat.memory)}`}>
        <img className="pixel avatar-img" src={modelIcon(seat.model)} alt={seat.name} />
        {!seat.alive && <img className="pixel avatar-dead" src={pixelIcon("death")} alt={tw().table.dead} />}
        {role && rolePortrait(role) && (
          <img className={`pixel avatar-role role-${role}`} src={rolePortrait(role)} alt={roleLabel(role)} title={roleLabel(role)} />
        )}
        {seat.votesAgainst > 0 && (
          <span key={seat.votesAgainst} className="votes">
            <img className="pixel" src={pixelIcon("vote")} alt="" />
            {seat.votesAgainst}
          </span>
        )}
        {seat.ready && seat.alive && <span className="ready" title={tw().table.ready}>✓</span>}
        {seat.mayor && seat.alive && <img className="pixel mayor" src={pixelIcon("mayor")} alt={tw().table.mayor} title={tw().table.mayor} />}
        {seat.lover && <img className="pixel lover" src={pixelIcon("lover")} alt={tw().table.lover} title={tw().table.lover} />}
        {seat.crowMarked && seat.alive && (
          <img className="pixel crow-mark" src={pixelIcon("feather")} alt={tw().table.crowMark} title={tw().table.crowMark} />
        )}
      </div>
      <div className="seat-name">{seat.player}</div>
      <div className="seat-model">{seat.name}</div>
      {role && <div className={`role role-${role}`}>{roleLabel(role)}</div>}
    </div>
  );
}

function Feed({ view }: { view: GameView }) {
  const box = useRef<HTMLDivElement>(null);
  const last = view.feed.length;
  // Scrolls the feed only: scrollIntoView would also move the page, away from the table on a phone.
  // Braces matter: recent browsers return a promise from scrollTo, and React would take any
  // returned value for a cleanup function.
  useEffect(() => {
    box.current?.scrollTo({ top: box.current.scrollHeight, behavior: "smooth" });
  }, [last]);
  const who = useMemo(() => feedPlayer(view), [view]);

  return (
    <div className="feed" ref={box}>
      {view.feed.map((entry) => (
        <FeedLine key={entry.key + entry.kind} entry={entry} who={who} />
      ))}
    </div>
  );
}

/** A player in the feed: their name in their seat colour, then the model playing them. */
export interface FeedPlayer {
  player: string;
  model: string;
  seat: number;
}

function Who({ who }: { who?: FeedPlayer }) {
  if (!who) return null;
  return (
    <>
      <b className="who" style={{ color: seatColor(who.seat) }}>
        {who.player}
      </b>
      <span className="who-model">({who.model})</span>
    </>
  );
}

export function feedPlayer(view: GameView) {
  return (seat?: number): FeedPlayer | undefined => {
    const s = seat === undefined ? undefined : view.seats[seat];
    return s && { player: s.player, model: s.name, seat: s.seat };
  };
}

export function FeedLine({ entry, who }: { entry: FeedEntry; who: (seat?: number) => FeedPlayer | undefined }) {
  useLang();
  const time = <span className="time">{formatClock(entry.timeMs)}</span>;
  switch (entry.kind) {
    case "speech":
    case "wolf":
      return (
        <div className={`line ${entry.kind}`}>
          {time}
          <Who who={who(entry.actor)} />
          {entry.kind === "wolf" && <span className="tag">{tw().table.wolves}</span>}
          <span className="text">{entry.text}</span>
        </div>
      );
    case "thought":
      return (
        <div className="line thought">
          {time}
          <Who who={who(entry.actor)} /> <span className="tag">{tw().table.thinks}</span>
          <span className="text">{entry.text}</span>
          {entry.note && <span className="note">{entry.note}</span>}
        </div>
      );
    case "interrupted":
      return (
        <div className="line interrupted">
          {time}
          <Who who={who(entry.actor)} /> <span className="tag">{tw().table.cut}</span>
          <span className="text">{entry.text}</span>
        </div>
      );
    case "phase":
      return <div className="line phase">{entry.text}</div>;
    case "result":
      return <div className="line result">{entry.text}</div>;
    default:
      return (
        <div className={`line ${entry.kind}`}>
          {time}
          <span className="text">{entry.text}</span>
        </div>
      );
  }
}
