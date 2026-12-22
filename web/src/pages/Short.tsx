import { useEffect, useMemo, useState } from "react";
import { api, useResource } from "../api";
import { gameModule } from "../games";
import { forceLang, t, useLang } from "../i18n";
import { sceneSize } from "./Stream";
import "../stream.css";

// A vertical short of one highlight (1080x1920), filmed by scripts/shorts/record.mjs for
// Shorts, TikTok and Reels: the replay of a match from a little before the moment to a little
// after, the moment's title on top. #/short/{matchId}?at={item}&title=...&before=22&after=12
// &speed=1.25&channel=login. Sets window.shortDone once the moment and its cards have played.

/** Longest silence kept: shorts have no time to lose. */
const MaxGapMs = 1500;
const TickMs = 100;

declare global {
  interface Window {
    shortDone?: boolean;
  }
}

export function Short({ id, query }: { id: string; query: URLSearchParams }) {
  const { data: timeline, error } = useResource(() => api.timeline(id), [id]);
  const lang = useLang();
  const at = Number(query.get("at") ?? 0);
  const before = Number(query.get("before") ?? 22) * 1000;
  // Real seconds after the moment: its cards (a death, a power) follow one another on screen.
  const after = Number(query.get("after") ?? 12) * 1000;
  const speed = Number(query.get("speed") ?? 1.25);
  const title = query.get("title");
  const channel = query.get("channel");
  const game = gameModule(timeline?.gameType);
  forceLang(query.get("lang") ?? timeline?.seats[0]?.language);

  // From a little before the moment (silences shortened as when playing) to a little after it.
  const span = useMemo(() => {
    if (!timeline) return undefined;
    const items = timeline.items;
    const index = Math.max(0, items.findIndex((i) => i.index === at));
    let played = 0;
    let first = index;
    while (first > 0 && played < before * speed) {
      played += Math.min(items[first].timeMs - items[first - 1].timeMs, MaxGapMs);
      first--;
    }
    return { start: items[first]?.timeMs ?? 0, moment: items[index]?.timeMs ?? 0 };
  }, [timeline, at, before, speed]);

  const [cursor, setCursor] = useState<number>();
  useEffect(() => {
    if (!span || !timeline) return;
    setCursor(span.start);
    window.shortDone = false;
    const items = timeline.items;
    let ending: ReturnType<typeof setTimeout> | undefined;
    const timer = setInterval(() => {
      setCursor((c) => {
        if (c === undefined) return c;
        let next = c + TickMs * speed;
        const upcoming = items.find((i) => i.timeMs > c);
        if (upcoming && upcoming.timeMs - c > MaxGapMs) next = Math.max(next, upcoming.timeMs - MaxGapMs);
        // The moment is on screen: the match goes on a little while its cards show, then the recorder stops.
        if (next >= span.moment && !ending) ending = setTimeout(() => (window.shortDone = true), after);
        return Math.min(next, timeline.durationMs);
      });
    }, TickMs);
    return () => {
      clearInterval(timer);
      if (ending) clearTimeout(ending);
    };
  }, [span, timeline, speed, after]);

  const view = useMemo(() => {
    if (!timeline || !game || cursor === undefined) return undefined;
    const shown = timeline.items.filter((i) => i.timeMs <= cursor);
    return game.fold(game.initialView(timeline.seats), shown, true);
  }, [timeline, game, cursor, lang]);

  const size = sceneSize(true);
  const scale = Math.min(innerWidth / size.width, innerHeight / size.height);
  if (error) return <div className="page warn">{error}</div>;
  if (!timeline || !game || !view) return null;
  const s = t().short;
  return (
    <div className="stream-viewport">
      <div className="stream vertical short" style={{ ...size, transform: `scale(${scale})` }}>
        <header className="short-top">
          <div className="short-brand">
            AI <span>Arena</span> <small>{s.tagline}</small>
          </div>
          {title && <div className="short-title">{title}</div>}
          <div className="short-status">
            <game.StreamStatus view={view} />
          </div>
        </header>
        <game.StreamScene view={view} showHidden matchId={timeline.matchId} vertical keyCuesOnly />
        <footer className="short-bottom">
          <b>{s.cta}</b>
          {channel && <span>twitch.tv/{channel}</span>}
        </footer>
      </div>
    </div>
  );
}
