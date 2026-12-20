import { useState } from "react";
import { api, useResource } from "../api";
import { MatchLine, ModelChip } from "../components/Common";
import { anyRoleLabel } from "../games";
import { t, useLang } from "../i18n";

export function Replays() {
  useLang();
  const { data, error } = useResource(() => api.matches(200), [], 60000);
  return (
    <div className="page">
      <h1>{t().nav.replays}</h1>
      {error && <p className="warn">{error}</p>}
      {data?.length === 0 && <p className="muted">{t().lists.noFinished}</p>}
      {data?.map((m) => <MatchLine key={m.id} match={m} href={`#/replay/${m.id}`} />)}
    </div>
  );
}

export function Schedule() {
  const { data, error } = useResource(api.channel, [], 15000);
  useLang();
  const l = t().lists;
  const budget = data?.budget;
  return (
    <div className="page">
      <h1>{t().nav.schedule}</h1>
      {error && <p className="warn">{error}</p>}
      {data?.now.match && (
        <p>{l.onAir(data.now.match.number, data.now.isReplay)}</p>
      )}
      <h3>{l.upcoming}</h3>
      {data?.upcoming.map((m) => <MatchLine key={m.id} match={m} />)}
      <h3>{l.recent}</h3>
      {data?.recent.map((m) => <MatchLine key={m.id} match={m} href={`#/replay/${m.id}`} />)}
      {budget && (
        <>
          <h3>{l.budget}</h3>
          <p>
            {l.budgetLine(
              budget.monthSpent.toFixed(2),
              budget.monthLimit.toFixed(2),
              budget.dayLimit !== undefined ? `${budget.daySpent.toFixed(2)} / ${budget.dayLimit.toFixed(2)}` : undefined,
              budget.maxPerMatch.toFixed(2),
            )}
          </p>
        </>
      )}
    </div>
  );
}

export function Ranking() {
  useLang();
  const l = t().lists;
  const [filter, setFilter] = useState({ ranked: "true", language: "", memory: "", personality: "", days: "" });
  const { data, error } = useResource(() => api.stats(filter), [JSON.stringify(filter)]);
  const set = (key: keyof typeof filter) => (e: React.ChangeEvent<HTMLSelectElement | HTMLInputElement>) =>
    setFilter({ ...filter, [key]: e.target.value });

  return (
    <div className="page">
      <h1>{t().nav.ranking}</h1>
      <div className="filters">
        <select value={filter.ranked} onChange={set("ranked")} aria-label={l.matchType}>
          <option value="true">{l.rankedMatches}</option>
          <option value="false">{l.freeMatches}</option>
          <option value="">{l.allMatches}</option>
        </select>
        <select value={filter.days} onChange={set("days")} aria-label={l.period}>
          {l.periods.map(([v, l]) => (
            <option key={v} value={v}>
              {l}
            </option>
          ))}
        </select>
        <input placeholder={l.language} value={filter.language} onChange={set("language")} />
        <input placeholder={l.memory} value={filter.memory} onChange={set("memory")} />
        <input placeholder={l.personality} value={filter.personality} onChange={set("personality")} />
      </div>
      <p className="muted">{l.explain}</p>
      {error && <p className="warn">{error}</p>}
      <table className="stats">
        <thead>
          <tr>
            <th>{t().lineup.model}</th>
            <th>{l.games}</th>
            <th>{l.wins}</th>
            <th>{l.rate}</th>
            <th>{l.cost}</th>
            <th>{l.invalid}</th>
          </tr>
        </thead>
        <tbody>
          {data?.models.map((s) => (
            <tr key={s.model}>
              <td>
                <ModelChip model={s.model} />
              </td>
              <td>{s.games}</td>
              <td>{s.wins}</td>
              <td>
                <Bar value={s.winRate} />
              </td>
              <td>{s.costUsd.toFixed(4)} $</td>
              <td>{s.fallbacks}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <h3>{l.byRole}</h3>
      <table className="stats">
        <thead>
          <tr>
            <th>{t().lineup.model}</th>
            <th>{t().lineup.role}</th>
            <th>{l.games}</th>
            <th>{l.rate}</th>
          </tr>
        </thead>
        <tbody>
          {data?.roles.map((s) => (
            <tr key={s.model + s.role}>
              <td>
                <ModelChip model={s.model} />
              </td>
              <td>{anyRoleLabel(s.role)}</td>
              <td>{s.games}</td>
              <td>
                <Bar value={s.winRate} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function Bar({ value }: { value: number }) {
  return (
    <span className="bar">
      <span style={{ width: `${Math.round(value * 100)}%` }} />
      <em>{(value * 100).toFixed(1)} %</em>
    </span>
  );
}
