import { useEffect, useMemo, useState } from "react";
import { api, useResource } from "../api";
import { HiddenToggle, Lineup } from "../components/Common";
import { formatClock } from "../arena";
import { gameModule, type GameModule } from "../games";
import { t, useLang } from "../i18n";
import type { MatchTimeline } from "../types";

/** Silences longer than this are skipped, as on the channel. */
const MaxGapMs = 6000;
const TickMs = 100;

export function Replay({ id }: { id: string }) {
  useLang();
  const { data: timeline, error } = useResource(() => api.timeline(id), [id]);
  if (error) return <div className="page empty">{t().replay.notFound(error)}</div>;
  if (!timeline) return <div className="page empty">{t().replay.loading}</div>;
  const game = gameModule(timeline.gameType);
  if (!game) return <div className="page empty">{t().unknownGame(timeline.gameType)}</div>;
  return <Player timeline={timeline} game={game} />;
}

function Player({ timeline, game }: { timeline: MatchTimeline; game: GameModule }) {
  const lang = useLang();
  const r = t().replay;
  const [cursor, setCursor] = useState(0);
  const [playing, setPlaying] = useState(true);
  const [speed, setSpeed] = useState(1);
  const [showHidden, setShowHidden] = useState(false);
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
          {t().match(timeline.number)} · {timeline.ranked ? t().ranked : t().free} · {t().players(timeline.seats.length)} ·{" "}
          {timeline.costUsd.toFixed(4)} USD
        </span>
        <span className="spacer" />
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
