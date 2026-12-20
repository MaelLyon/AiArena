import { useEffect, useRef, useState } from "react";
import type { LiveChannel } from "../api";

// What every page of the Twitch extension shares: Twitch's context, and the channel delayed
// to match the video, so a viewer never reads what the video has not shown yet.

export interface TwitchContext {
  hlsLatencyBroadcaster?: number;
  theme?: "light" | "dark";
}

declare global {
  interface Window {
    Twitch?: { ext?: { onContext(callback: (context: TwitchContext, changed: string[]) => void): void } };
  }
}

/** How far the video lags behind the arena's channel, from Twitch; 0 outside Twitch. */
export function useVideoLatency() {
  const [ms, setMs] = useState(0);
  useEffect(() => {
    window.Twitch?.ext?.onContext((context) => {
      if (typeof context.hlsLatencyBroadcaster === "number") setMs(Math.max(0, context.hlsLatencyBroadcaster * 1000));
    });
  }, []);
  return ms;
}

/** The channel as the viewer sees it on the video: each change applied after the video's lag. */
export function useDelayed(value: LiveChannel, delayMs: number) {
  const queue = useRef<{ at: number; value: LiveChannel }[]>([]);
  const [shown, setShown] = useState(value);
  useEffect(() => {
    queue.current.push({ at: performance.now(), value });
  }, [value]);
  useEffect(() => {
    const timer = setInterval(() => {
      const due = performance.now() - delayMs;
      let latest: LiveChannel | undefined;
      while (queue.current.length > 0 && queue.current[0].at <= due) latest = queue.current.shift()!.value;
      if (latest) setShown(latest);
    }, 200);
    return () => clearInterval(timer);
  }, [delayMs]);
  return shown;
}

