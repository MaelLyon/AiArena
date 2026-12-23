import { modelColor, modelIcon, playedWhen, seatLabels, shortModel } from "../arena";
import { outcomeLabel, type GameModule } from "../games";
import { t, useLang } from "../i18n";
import type { MatchSummary, TimelineSeat } from "../types";

export function HiddenToggle({ value, onChange }: { value: boolean; onChange: (v: boolean) => void }) {
  useLang();
  return (
    <label className="toggle" title={t().hidden.title}>
      <input type="checkbox" checked={value} onChange={(e) => onChange(e.target.checked)} />
      {t().hidden.label}
    </label>
  );
}

export function ModelChip({ model }: { model: string }) {
  useLang();
  return (
    <span className="chip" style={{ borderColor: modelColor(model) }}>
      <span className="dot" style={{ background: modelColor(model) }} />
      {shortModel(model)}
    </span>
  );
}

/** `dated`: with the day and time the match was played. */
export function MatchLine({ match, href, dated }: { match: MatchSummary; href?: string; dated?: boolean }) {
  useLang();
  const models = Object.entries(
    match.models.reduce<Record<string, number>>((acc, m) => ({ ...acc, [m]: (acc[m] ?? 0) + 1 }), {}),
  );
  const content = (
    <>
      <span className="num">#{match.number}</span>
      {dated && match.endedAt && <span className="when">{playedWhen(match.endedAt)}</span>}
      <span className={`kind ${match.ranked ? "ranked" : ""}`}>{match.ranked ? t().ranked : t().free}</span>
      <span className="players">{t().players(match.players)}</span>
      <span className="models">
        {models.map(([m, n]) => (
          <span key={m}>
            {n}× <ModelChip model={m} />
          </span>
        ))}
      </span>
      {match.outcome && <span className="outcome">{outcomeLabel(match.gameType, match.outcome)}</span>}
    </>
  );
  return href ? (
    <a className="match-line" href={href}>
      {content}
    </a>
  ) : (
    <div className="match-line">{content}</div>
  );
}

/** Players and their settings; roles and results only once known. */
export function Lineup({ seats, game }: { seats: TimelineSeat[]; game?: GameModule }) {
  useLang();
  const labels = seatLabels(seats);
  const l = t().lineup;
  return (
    <table className="lineup">
      <thead>
        <tr>
          <th>{l.player}</th>
          <th>{l.model}</th>
          <th>{l.personality}</th>
          <th>{l.memory}</th>
          <th>{l.role}</th>
          <th></th>
        </tr>
      </thead>
      <tbody>
        {seats.map((s, i) => (
          <tr key={s.seat} className={s.won ? "won" : ""}>
            <td className="lineup-player">
              <img className="pixel" src={modelIcon(s.model)} alt="" />
              <span>
                {s.name}
                <small>{labels[i]}</small>
              </span>
            </td>
            <td>
              <ModelChip model={s.model} />
            </td>
            <td>{s.personality}</td>
            <td>{s.memory}</td>
            <td>{s.role ? (game ? game.roleLabel(s.role) : s.role) : ""}</td>
            <td>{s.won === undefined ? "" : s.won ? "🏆" : ""}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
