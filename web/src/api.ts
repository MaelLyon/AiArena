import { useEffect, useRef, useState } from "react";
import * as signalR from "@microsoft/signalr";
import type { BehaviorCases, BettorsResponse, ClipInfo, FollowersInfo, LiveSlotInfo, RecentWin, ChannelInfo, ChannelSnapshot, MatchSummary, MatchTimeline, StatsResponse, TimelineItem } from "./types";
import type { BaseView } from "./games/types";

/** Where the server is: the page's own origin on the site, the arena's address in the Twitch extension. */
export const apiBase: string = import.meta.env.VITE_API_BASE ?? "";

async function get<T>(url: string): Promise<T> {
  const response = await fetch(apiBase + url);
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
  return response.json() as Promise<T>;
}

export const api = {
  channel: () => get<ChannelInfo>("/api/channel"),
  matches: (limit = 100) => get<MatchSummary[]>(`/api/matches?limit=${limit}`),
  timeline: (id: string) => get<MatchTimeline>(`/api/matches/${id}/timeline`),
  stats: (query: Record<string, string>) =>
    get<StatsResponse>(`/api/stats?${new URLSearchParams(Object.entries(query).filter(([, v]) => v !== ""))}`),
  bettors: (query: Record<string, string>) =>
    get<BettorsResponse>(`/api/bettors?${new URLSearchParams(Object.entries(query).filter(([, v]) => v !== ""))}`),
  followers: () => get<FollowersInfo>("/api/followers"),
  liveSlot: () => get<LiveSlotInfo | null>("/api/live-slot"),
  clips: (limit = 12) => get<ClipInfo[]>(`/api/clips?limit=${limit}`),
  recentWins: (limit = 10) => get<RecentWin[]>(`/api/bettors/recent?limit=${limit}`),
  behaviorCases: (key: string, query: Record<string, string>) =>
    get<BehaviorCases>(`/api/behavior/${encodeURIComponent(key)}?${new URLSearchParams(Object.entries(query).filter(([, v]) => v !== ""))}`),
};

/** Loads a resource, and reloads it every `refreshMs` when given. */
export function useResource<T>(load: () => Promise<T>, deps: unknown[], refreshMs?: number) {
  const [data, setData] = useState<T>();
  const [error, setError] = useState<string>();
  useEffect(() => {
    let cancelled = false;
    const run = () =>
      load()
        .then((d) => !cancelled && (setData(d), setError(undefined)))
        .catch((e: Error) => !cancelled && setError(e.message));
    run();
    const timer = refreshMs ? setInterval(run, refreshMs) : undefined;
    return () => {
      cancelled = true;
      if (timer) clearInterval(timer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, deps);
  return { data, error };
}

export interface LiveChannel {
  connected: boolean;
  status: ChannelSnapshot["status"];
  match?: MatchTimeline;
  isReplay: boolean;
  items: TimelineItem[];
  /** Full result, received when the match ends on screen. */
  result?: MatchTimeline;
  /** Increases at each match start and end, to refresh the schedule. */
  version: number;
}

/** Follows the channel over SignalR: a snapshot on connection, then items as they air. */
export function useChannel(): LiveChannel {
  const [state, setState] = useState<LiveChannel>({ connected: false, status: "Idle", isReplay: false, items: [], version: 0 });
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const connection = new signalR.HubConnectionBuilder()
      .withUrl(apiBase + "/hubs/channel", { withCredentials: false })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
      .build();

    connection.on("snapshot", (s: ChannelSnapshot) =>
      setState((old) => ({
        ...old,
        connected: true,
        status: s.status,
        match: s.match,
        isReplay: s.isReplay,
        items: s.items,
        result: s.status === "Intermission" ? s.match : undefined,
      })),
    );
    connection.on("matchStarted", (header: MatchTimeline, isReplay: boolean) =>
      setState((old) => ({ ...old, status: "Live", match: header, isReplay, items: [], result: undefined, version: old.version + 1 })),
    );
    connection.on("items", (items: TimelineItem[]) => setState((old) => ({ ...old, items: [...old.items, ...items] })));
    connection.on("matchEnded", (result: MatchTimeline) =>
      setState((old) => ({ ...old, status: "Intermission", result, version: old.version + 1 })),
    );
    connection.onreconnecting(() => setState((old) => ({ ...old, connected: false })));
    // The server sends a fresh snapshot on every (re)connection.
    connection.onreconnected(() => setState((old) => ({ ...old, connected: true })));

    // A connection stopped while starting must not restart: it would deliver every item twice.
    let stopped = false;
    const start = () => connection.start().catch(() => !stopped && setTimeout(start, 5000));
    start();
    return () => {
      stopped = true;
      connection.stop();
      started.current = false;
    };
  }, []);

  return state;
}

/**
 * Lets the clock of a live view run between broadcast items, instead of jumping at each one.
 * The channel airs virtual time at real pace (Broadcast:Speed 1), but cuts silences longer
 * than its MaxGap: the clock never runs more than that ahead of the last item.
 */
export function useTickingView<V extends BaseView>(view: V | undefined, running: boolean, maxAheadMs = 45000): V | undefined {
  const [now, setNow] = useState(() => performance.now());
  const [base, setBase] = useState({ timeMs: -1, at: 0 });
  if (view && view.timeMs !== base.timeMs) setBase({ timeMs: view.timeMs, at: performance.now() });
  useEffect(() => {
    if (!running) return;
    const timer = setInterval(() => setNow(performance.now()), 250);
    return () => clearInterval(timer);
  }, [running]);
  if (!view || !running || view.timeMs !== base.timeMs) return view;
  const ahead = Math.min(maxAheadMs, Math.max(0, now - base.at));
  return ahead > 0 ? { ...view, timeMs: view.timeMs + ahead } : view;
}
