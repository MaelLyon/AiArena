import { useEffect, useState } from "react";
import { useChannel } from "../api";
import { useStream } from "../pages/Stream";
import { t } from "../i18n";
import { useDelayed, useVideoLatency } from "./twitch";

// Twitch panel, video component and mobile view: one page that adapts to its frame, from a
// phone or a 318 px panel to a wide component. Players and chat come from the game module.

const ShowHidden = true;

type Tab = "players" | "chat";

/** Wide frames show the players and the chat side by side; narrow ones switch with tabs. */
function useWide() {
  const compute = () => innerWidth >= 560;
  const [wide, setWide] = useState(compute);
  useEffect(() => {
    const onResize = () => setWide(compute());
    addEventListener("resize", onResize);
    return () => removeEventListener("resize", onResize);
  }, []);
  return wide;
}

export function Companion({ format }: { format: string }) {
  const latency = useVideoLatency();
  const channel = useDelayed(useChannel(), latency);
  const { game, view } = useStream(channel, ShowHidden, null);
  const wide = useWide();
  const [tab, setTab] = useState<Tab>("players");
  const match = channel.match;
  const live = channel.status === "Live";
  const badge = live ? (channel.isReplay ? t().badge.replay : t().badge.live) : channel.status === "Intermission" ? t().badge.intermission : t().badge.offAir;
  const outcome = channel.status === "Intermission" && channel.result ? game?.outcomeLabel(channel.result.outcome) : undefined;
  const ready = channel.status !== "Idle" && view && game;

  return (
    <div className={`cmp cmp-${format} ${wide ? "wide" : "narrow"}`}>
      <header className="cmp-head">
        <span className="cmp-logo">
          AI <b>Arena</b>
        </span>
        <span className={`cmp-badge ${live && !channel.isReplay ? "on" : ""}`}>{badge}</span>
        {match && (
          <span className="cmp-match">
            {game?.name() ?? match.gameType} · #{match.number}
          </span>
        )}
      </header>
      {outcome && <div className="cmp-outcome">{outcome}</div>}

      {!ready ? (
        <p className="cmp-empty">{channel.status === "Idle" ? t().stream.idle : t().extension.waiting}</p>
      ) : wide ? (
        <div className="cmp-split">
          <section className="cmp-pane">{game.PlayerList && <game.PlayerList view={view} showHidden={ShowHidden} />}</section>
          <section className="cmp-pane chat">{game.ChatLog && <game.ChatLog view={view} />}</section>
        </div>
      ) : (
        <>
          <nav className="cmp-tabs" role="tablist">
            <button role="tab" aria-selected={tab === "players"} className={tab === "players" ? "on" : ""} onClick={() => setTab("players")}>
              {t().extension.players}
            </button>
            <button role="tab" aria-selected={tab === "chat"} className={tab === "chat" ? "on" : ""} onClick={() => setTab("chat")}>
              {t().extension.chat}
            </button>
          </nav>
          <section className={`cmp-pane ${tab === "chat" ? "chat" : ""}`}>
            {tab === "players"
              ? game.PlayerList && <game.PlayerList view={view} showHidden={ShowHidden} />
              : game.ChatLog && <game.ChatLog view={view} />}
          </section>
        </>
      )}
    </div>
  );
}
