import { useEffect, useRef, useState } from "react";
import { modelColor, modelIcon, seatColor } from "../../arena";
import { useLang } from "../../i18n";
import { FeedLine, feedPlayer } from "./Stage";
import { tw } from "./i18n";
import { roleLabel, rolePortrait, type GameView } from "./view";

// Werewolf in the Twitch extension: the card of a hovered seat, and the whole chat.

export function SeatCard({ view, seat, showHidden }: { view: GameView; seat: number; showHidden: boolean }) {
  useLang();
  const s = view.seats[seat];
  if (!s) return null;
  const w = tw();
  const role = s.role && (s.roleRevealed || showHidden) ? s.role : undefined;
  return (
    <div className="ww-card" style={{ ["--model" as string]: modelColor(s.model), ["--seat" as string]: seatColor(s.seat) }}>
      <header>
        <img className="pixel ww-card-avatar" src={modelIcon(s.model)} alt="" />
        <div>
          <div className="ww-card-player">{s.player}</div>
          <div className="ww-card-model">{s.name}</div>
        </div>
        <span className={`ww-card-state ${s.alive ? "alive" : "dead"}`}>{s.alive ? w.card.alive : w.card.dead}</span>
      </header>
      {role ? (
        <div className={`ww-card-role role-${role}`}>
          {rolePortrait(role) && <img className="pixel" src={rolePortrait(role)} alt="" />}
          <div>
            <div className="ww-card-role-name">{roleLabel(role)}</div>
            <p>{w.roleHelp[role] ?? ""}</p>
          </div>
        </div>
      ) : (
        <div className="ww-card-role hidden">
          <div className="ww-card-role-name">{w.card.hiddenRole}</div>
        </div>
      )}
      {s.mayor && <p className="ww-card-note">{w.card.mayor}</p>}
      {s.lover && <p className="ww-card-note">{w.card.lover}</p>}
      <dl>
        <dt>{w.card.personality}</dt>
        <dd>{s.personality}</dd>
      </dl>
    </div>
  );
}

export function ChatLog({ view }: { view: GameView }) {
  useLang();
  const who = feedPlayer(view);
  const box = useRef<HTMLDivElement>(null);
  const pinned = useRef(true);
  const count = view.feed.length;
  // Follows new lines while the viewer is at the bottom; scrolling up stops following.
  useEffect(() => {
    const el = box.current;
    if (el && pinned.current) el.scrollTop = el.scrollHeight;
  }, [count]);
  return (
    <div
      className="ww-chat feed"
      ref={box}
      onScroll={(e) => {
        const el = e.currentTarget;
        pinned.current = el.scrollHeight - el.scrollTop - el.clientHeight < 40;
      }}
    >
      {count === 0 && <p className="muted">{tw().card.noChat}</p>}
      {view.feed.map((entry) => (
        <FeedLine key={entry.key + entry.kind} entry={entry} who={who} />
      ))}
    </div>
  );
}

/** The players in seat order; one opens its card. Dead players are dimmed. */
export function PlayerList({ view, showHidden }: { view: GameView; showHidden: boolean }) {
  useLang();
  const [open, setOpen] = useState<number>();
  const w = tw();
  const alive = view.seats.filter((s) => s.alive).length;
  return (
    <div className="ww-players">
      <div className="ww-players-phase">
        {view.phase === "night" && w.feed.night(view.round)}
        {view.phase === "day" && w.feed.day(view.round)}
        {view.phase === "setup" && w.phase.dealing}
        {view.phase === "end" && w.phase.end}
        <span>
          {alive}/{view.seats.length} {w.card.alive}
        </span>
      </div>
      {view.seats.map((s) => {
        const role = s.role && (s.roleRevealed || showHidden) ? s.role : undefined;
        const expanded = open === s.seat;
        return (
          <div key={s.seat} className={`ww-player ${s.alive ? "" : "dead"} ${expanded ? "open" : ""}`}>
            <button
              className="ww-player-row"
              onClick={() => setOpen(expanded ? undefined : s.seat)}
              aria-expanded={expanded}
              style={{ ["--seat" as string]: seatColor(s.seat) }}
            >
              <img className="pixel" src={modelIcon(s.model)} alt="" />
              <span className="ww-player-name">{s.player}</span>
              {s.mayor && <span title={w.card.mayor}>★</span>}
              {s.lover && <span title={w.card.lover}>♥</span>}
              <span className={`ww-player-role ${role ? `role-${role}` : ""}`}>{role ? roleLabel(role) : "?"}</span>
            </button>
            {expanded && (
              <div className="ww-player-card">
                <SeatCard view={view} seat={s.seat} showHidden={showHidden} />
              </div>
            )}
          </div>
        );
      })}
    </div>
  );
}
