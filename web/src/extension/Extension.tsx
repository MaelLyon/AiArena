import { useEffect, useState } from "react";
import { useChannel } from "../api";
import { useDelayed, useVideoLatency } from "./twitch";
import { Height, StreamFrame, useStream, Width } from "../pages/Stream";
import { t } from "../i18n";

// Twitch video overlay: lies on the stream's video. An invisible copy of the stream scene,
// laid exactly over the video, tells which seat the pointer is on; the game draws the card
// of that seat and the chat. Generic: every game part comes from the game module.

/** The stream shows the players' roles and thoughts (Stream's default): so does the overlay. */
const ShowHidden = true;

/** Where the 16:9 video sits in the player (letterboxed when the player is not 16:9). */
function useVideoBox() {
  const compute = () => {
    const width = Math.min(innerWidth, (innerHeight * Width) / Height);
    const height = (width * Height) / Width;
    return { left: (innerWidth - width) / 2, top: (innerHeight - height) / 2, width, height };
  };
  const [box, setBox] = useState(compute);
  useEffect(() => {
    const onResize = () => setBox(compute());
    addEventListener("resize", onResize);
    return () => removeEventListener("resize", onResize);
  }, []);
  return box;
}

interface Hover {
  seat: number;
  rect: DOMRect;
}

export function Extension() {
  const latency = useVideoLatency();
  const channel = useDelayed(useChannel(), latency);
  const stream = useStream(channel, ShowHidden, null);
  const box = useVideoBox();
  const [hover, setHover] = useState<Hover>();
  const [chatOpen, setChatOpen] = useState(false);
  const { game, view } = stream;
  const live = channel.status === "Live" && !!view && !!game;
  // The chat stays readable on the end screen, until the next match.
  const chat = channel.status !== "Idle" && !!view && !!game?.ChatLog;

  const onPointer = (e: React.PointerEvent) => {
    const el = (e.target as Element).closest("[data-seat]");
    if (!el) return setHover(undefined);
    const seat = Number(el.getAttribute("data-seat"));
    if (hover?.seat !== seat) setHover({ seat, rect: el.getBoundingClientRect() });
  };

  return (
    <div className="ext">
      <div
        className="ext-video"
        style={{ left: box.left, top: box.top, width: box.width, height: box.height }}
        onPointerMove={onPointer}
        onPointerLeave={() => setHover(undefined)}
      >
        <StreamFrame className="ext-ghost" channel={channel} stream={stream} showHidden={ShowHidden} scale={box.width / Width} />
      </div>

      {live && hover && game.SeatCard && (
        <div className="ext-card" style={cardPosition(hover.rect)}>
          <game.SeatCard view={view} seat={hover.seat} showHidden={ShowHidden} />
        </div>
      )}

      {chat && game.ChatLog && (
        <>
          {!chatOpen && (
            <button className="ext-toggle" onClick={() => setChatOpen(true)} title={t().extension.openChat}>
              💬 <span>{t().extension.chat}</span>
            </button>
          )}
          {chatOpen && (
            <aside className="ext-chat" style={{ top: box.top + box.height * 0.08, bottom: innerHeight - box.top - box.height * 0.86 }}>
              <header>
                <strong>{t().extension.chat}</strong>
                <button onClick={() => setChatOpen(false)} aria-label={t().extension.close}>
                  ✕
                </button>
              </header>
              <game.ChatLog view={view} />
            </aside>
          )}
        </>
      )}
    </div>
  );
}

/** Beside the seat, on the side with room, kept inside the player. */
function cardPosition(rect: DOMRect): React.CSSProperties {
  const width = 300;
  const gap = 12;
  const right = rect.right + gap + width <= innerWidth;
  const left = right ? rect.right + gap : Math.max(8, rect.left - gap - width);
  const top = Math.min(Math.max(8, rect.top + rect.height / 2 - 90), innerHeight - 200);
  return { left, top, width };
}
