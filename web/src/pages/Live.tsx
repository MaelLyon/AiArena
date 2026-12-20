import { useMemo, useState } from "react";
import { api, useChannel, useResource, useTickingView } from "../api";
import { HiddenToggle, Lineup, MatchLine } from "../components/Common";
import { gameModule } from "../games";
import { t, useLang } from "../i18n";

export function Live() {
  const lang = useLang();
  const channel = useChannel();
  const [showHidden, setShowHidden] = useState(false);
  const info = useResource(api.channel, [channel.version], 30000);

  const game = gameModule(channel.match?.gameType ?? channel.result?.gameType);
  const folded = useMemo(
    () => (channel.match && game ? game.fold(game.initialView(channel.match.seats), channel.items, showHidden) : undefined),
    [channel.match, channel.items, showHidden, lang, game],
  );
  const view = useTickingView(folded, channel.status === "Live");

  const b = t().badge;
  const badge = (channel.status === "Live" ? (channel.isReplay ? b.replay : b.live) : channel.status === "Intermission" ? b.intermission : b.offAir).toUpperCase();

  return (
    <div className="page live">
      <div className="toolbar">
        <span className={`badge ${channel.status === "Live" && !channel.isReplay ? "on-air" : ""}`}>{badge}</span>
        {channel.match && (
          <span>
            {t().match(channel.match.number)} · {channel.match.ranked ? t().ranked : t().free} · {t().players(channel.match.seats.length)}
          </span>
        )}
        {!channel.connected && <span className="warn">{t().live.connecting}</span>}
        <span className="spacer" />
        <HiddenToggle value={showHidden} onChange={setShowHidden} />
      </div>

      <div className="live-grid">
        <div>
          {view && game ? (
            <game.Stage view={view} showHidden={showHidden} />
          ) : channel.match && !game ? (
            <div className="empty">{t().unknownGame(channel.match.gameType)}</div>
          ) : (
            <div className="empty">{t().live.nothing}</div>
          )}
          {channel.status === "Intermission" && channel.result && (
            <div className="result-panel">
              <h2>{game?.outcomeLabel(channel.result.outcome) ?? channel.result.outcome}</h2>
              <p>{game ? game.reasonLabel(channel.result.reason) : channel.result.reason}</p>
              <Lineup seats={channel.result.seats} game={game} />
              <a href={`#/replay/${channel.result.matchId}`}>{t().live.watchAgain}</a>
            </div>
          )}
        </div>

        <aside className="side">
          <h3>{t().live.upNext}</h3>
          {info.data?.upcoming.length ? (
            info.data.upcoming.map((m) => <MatchLine key={m.id} match={m} />)
          ) : (
            <p className="muted">{t().live.nothingScheduled}</p>
          )}
          <h3>{t().live.latest}</h3>
          {info.data?.recent.map((m) => <MatchLine key={m.id} match={m} href={`#/replay/${m.id}`} />)}
          {channel.match && channel.status === "Live" && (
            <>
              <h3>{t().live.players}</h3>
              <Lineup seats={channel.match.seats} game={game} />
            </>
          )}
        </aside>
      </div>
    </div>
  );
}
