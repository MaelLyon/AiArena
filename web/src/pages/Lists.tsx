import { useState } from "react";
import { api, useResource } from "../api";
import { MatchLine, ModelChip } from "../components/Common";
import { slotWhen } from "../arena";
import { anyBehaviorLabel, anyRoleLabel } from "../games";
import { t, useLang } from "../i18n";
import { NewScenarioButton } from "./AdminEvals";
import type { BehaviorStats } from "../types";

export function Replays() {
  useLang();
  const { data, error } = useResource(() => api.matches(200), [], 60000);
  const clips = useResource(() => api.clips(8), [], 120000).data ?? [];
  const l = t().lists;
  return (
    <div className="page">
      <h1>{t().nav.replays}</h1>
      {clips.length > 0 && (
        <>
          <h3>{l.clips}</h3>
          <ul className="clips">
            {clips.map((c) => (
              <li key={c.id}>
                <a href={c.url} target="_blank" rel="noopener noreferrer" title={l.clipWatch}>
                  🎬 {c.title}
                </a>{" "}
                <a className="muted" href={`#/replay/${c.matchId}`} title={l.replayAt}>
                  {l.clipLine(c.matchNumber)}
                </a>
              </li>
            ))}
          </ul>
          <h3>{t().nav.replays}</h3>
        </>
      )}
      {error && <p className="warn">{error}</p>}
      {data?.length === 0 && <p className="muted">{t().lists.noFinished}</p>}
      {data?.map((m) => <MatchLine key={m.id} match={m} href={`#/replay/${m.id}`} dated />)}
    </div>
  );
}

export function Schedule() {
  const { data, error } = useResource(api.channel, [], 15000);
  const slot = useResource(api.liveSlot, [], 300000).data;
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
      {slot && (
        <p className="live-slot">
          <b>{slot.onNow ? l.liveNow(slot.title) : l.nextLive(slot.title, slotWhen(slot.start, slot.timeZone), slot.matches)}</b>
        </p>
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
  const behavior = data?.behavior ?? [];
  const find = (model: string, key: string, role?: string) =>
    behavior.find((b) => b.model === model && b.key === key && (role === undefined ? b.role == null : b.role === role));
  // The game's own indicators: every key the decisions do not share, in the server's order.
  const gameKeys = [...new Set(behavior.filter((b) => b.role == null && !DECISION_KEYS.includes(b.key)).map((b) => b.key))];
  const behaviorModels = [...new Set(behavior.filter((b) => gameKeys.includes(b.key)).map((b) => b.model))];
  // The decisions behind a cell, with the leaderboard's filters.
  const cases = (key: string, model: string, role?: string) =>
    `#/behavior/${encodeURIComponent(key)}?${new URLSearchParams(
      Object.entries({ ...filter, model, role: role ?? "", occurred: "true" }).filter(([, v]) => v !== ""),
    )}`;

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
            <th title={l.invalidTitle}>{l.invalid}</th>
            <th title={l.fallbackTitle}>{l.fallback}</th>
            <th title={l.tokensTitle}>{l.tokens}</th>
            <th title={l.latencyTitle}>{l.latency}</th>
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
              <td>
                <Share stat={find(s.model, "invalid_reply")} href={cases("invalid_reply", s.model)} />
              </td>
              <td>
                <Share stat={find(s.model, "fallback")} href={cases("fallback", s.model)} />
              </td>
              <td>
                <Tokens input={find(s.model, "input_tokens")} output={find(s.model, "output_tokens")} />
              </td>
              <td>
                <Latency stat={find(s.model, "latency_ms")} />
              </td>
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
            <th title={l.invalidTitle}>{l.invalid}</th>
            <th title={l.latencyTitle}>{l.latency}</th>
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
              <td>
                <Share stat={find(s.model, "invalid_reply", s.role)} href={cases("invalid_reply", s.model, s.role)} />
              </td>
              <td>
                <Latency stat={find(s.model, "latency_ms", s.role)} />
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      {gameKeys.length > 0 && (
        <>
          <h3>{l.behavior}</h3>
          <p className="muted">{l.behaviorExplain}</p>
          <table className="stats">
            <thead>
              <tr>
                <th>{t().lineup.model}</th>
                {gameKeys.map((key) => {
                  const [label, help] = anyBehaviorLabel(key) ?? [key, key];
                  return (
                    <th key={key} title={help}>
                      {label}
                    </th>
                  );
                })}
              </tr>
            </thead>
            <tbody>
              {behaviorModels.map((model) => (
                <tr key={model}>
                  <td>
                    <ModelChip model={model} />
                  </td>
                  {gameKeys.map((key) => (
                    <td key={key}>
                      <Share stat={find(model, key)} count href={cases(key, model)} />
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </div>
  );
}

/** Indicators every game shares, computed from the decisions (server: DecisionMetrics). */
const DECISION_KEYS = ["invalid_reply", "fallback", "input_tokens", "output_tokens", "latency_ms"];

/**
 * A share of occasions, with their number when `count`; a dash when there was no occasion.
 * With `href`, a link to the decisions behind it.
 */
function Share({ stat, count, href }: { stat?: BehaviorStats; count?: boolean; href?: string }) {
  if (!stat || stat.opportunities === 0) return <span className="muted">–</span>;
  const l = t().lists;
  const content = (
    <>
      {(stat.rate * 100).toFixed(1)} %{count && <span className="muted"> ({stat.opportunities})</span>}
    </>
  );
  return href ? (
    <a href={href} title={`${l.occasions(stat.opportunities)} · ${l.seeCases}`}>
      {content}
    </a>
  ) : (
    <span title={l.occasions(stat.opportunities)}>{content}</span>
  );
}

/** Label and explanation of an indicator, the game's or the decisions'. */
export function indicatorLabel(key: string): [string, string] {
  const l = t().lists;
  if (key === "invalid_reply") return [l.invalid, l.invalidTitle];
  if (key === "fallback") return [l.fallback, l.fallbackTitle];
  if (l.errorKinds[key]) return l.errorKinds[key];
  return anyBehaviorLabel(key) ?? [key, key];
}

/** The decisions behind a behaviour indicator, each opening the replay right there. */
export function BehaviorCasesPage({ indicator, query }: { indicator: string; query: URLSearchParams }) {
  useLang();
  const c = t().cases;
  const [occurred, setOccurred] = useState(query.get("occurred") ?? "true");
  const filters = Object.fromEntries(
    ["ranked", "model", "role", "language", "memory", "personality", "days"].map((k) => [k, query.get(k) ?? ""]),
  );
  const { data, error } = useResource(
    () => api.behaviorCases(indicator, { ...filters, occurred, limit: "200" }),
    [indicator, query.toString(), occurred],
  );
  const [label, help] = indicatorLabel(indicator);
  const shown = data?.cases ?? [];
  const role = filters.role;

  return (
    <div className="page">
      <p>
        <a href="#/ranking">{c.back}</a>
      </p>
      <h1>{label}</h1>
      <p className="muted">{help}</p>
      <div className="filters">
        {filters.model && <ModelChip model={filters.model} />}
        {role && <span>{anyRoleLabel(role)}</span>}
        <select value={occurred} onChange={(e) => setOccurred(e.target.value)} aria-label={c.show}>
          <option value="true">{c.occurred}</option>
          <option value="false">{c.notOccurred}</option>
          <option value="">{c.both}</option>
        </select>
      </div>
      {error && <p className="warn">{error}</p>}
      {data && <p className="muted">{data.cases.length ? c.total(data.cases.length, data.total) : c.none}</p>}
      {data && data.seatsWithoutReferences > 0 && <p className="muted">{c.withoutReferences(data.seatsWithoutReferences)}</p>}
      {shown.length > 0 && (
        <table className="stats cases">
          <thead>
            <tr>
              <th>{c.match}</th>
              <th>{c.round}</th>
              <th>{c.player}</th>
              <th>{c.decision}</th>
              <th>{c.thought}</th>
              <th>{c.verdict}</th>
            </tr>
          </thead>
          <tbody>
            {shown.map((x) => (
              <tr key={`${x.matchId}-${x.action}`}>
                <td>
                  <a href={`#/replay/${x.matchId}?action=${x.action}`} title={c.open}>
                    {t().match(x.number)}
                  </a>
                  <div>
                    <NewScenarioButton matchId={x.matchId} action={x.action} indicator={indicator} />
                  </div>
                </td>
                <td>{x.round ?? "–"}</td>
                <td>
                  {x.seatName}
                  {x.role && <span className="muted"> · {anyRoleLabel(x.role)}</span>}
                  {!filters.model && (
                    <>
                      {" "}
                      <ModelChip model={x.model} />
                    </>
                  )}
                </td>
                <td>
                  <code>{x.kind}</code>
                  {x.targetName && <> → {x.targetName}</>}
                  {x.text && <q>{x.text}</q>}
                  {x.isFallback && <span className="warn"> ({c.fallback})</span>}
                  {x.errors.length > 0 && (
                    <details>
                      <summary className="muted">
                        {c.errors} ({x.errors.length})
                      </summary>
                      <ul>
                        {x.errors.map((e, i) => (
                          <li key={i}>{e}</li>
                        ))}
                      </ul>
                    </details>
                  )}
                </td>
                <td className="thought">{x.thought ?? "–"}</td>
                <td>{x.occurred ? c.yes : c.no}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </div>
  );
}

function Tokens({ input, output }: { input?: BehaviorStats; output?: BehaviorStats }) {
  if (!input || !output) return <span className="muted">–</span>;
  return (
    <span>
      {Math.round(input.rate).toLocaleString(t().locale)} / {Math.round(output.rate).toLocaleString(t().locale)}
    </span>
  );
}

function Latency({ stat }: { stat?: BehaviorStats }) {
  if (!stat) return <span className="muted">–</span>;
  return <span>{(stat.rate / 1000).toFixed(1)} s</span>;
}

function Bar({ value }: { value: number }) {
  return (
    <span className="bar">
      <span style={{ width: `${Math.round(value * 100)}%` }} />
      <em>{(value * 100).toFixed(1)} %</em>
    </span>
  );
}

/** Spectators who bet their Twitch channel points on the matches, best first. */
export function Bettors() {
  useLang();
  const b = t().bettors;
  const [filter, setFilter] = useState({ sort: "net", days: "" });
  const { data, error } = useResource(() => api.bettors({ ...filter, limit: "100" }), [JSON.stringify(filter)], 60000);
  const set = (key: keyof typeof filter) => (e: React.ChangeEvent<HTMLSelectElement>) => setFilter({ ...filter, [key]: e.target.value });
  const points = (n: number) => n.toLocaleString(t().locale);
  return (
    <div className="page">
      <h1>{b.title}</h1>
      <p>{b.explain}</p>
      <div className="filters">
        <select value={filter.sort} onChange={set("sort")} aria-label={b.sort}>
          {b.sorts.map(([v, label]) => (
            <option key={v} value={v}>
              {label}
            </option>
          ))}
        </select>
        <select value={filter.days} onChange={set("days")} aria-label={t().lists.period}>
          {t().lists.periods.map(([v, label]) => (
            <option key={v} value={v}>
              {label}
            </option>
          ))}
        </select>
      </div>
      <p className="muted">{b.partial}</p>
      {error && <p className="warn">{error}</p>}
      {data && data.bettors.length === 0 && <p className="muted">{b.none}</p>}
      {data && data.bettors.length > 0 && (
        <>
          <p className="muted">{b.summary(data.predictions, points(data.pointsUsed))}</p>
          <table className="stats bettors">
            <thead>
              <tr>
                <th>{b.rank}</th>
                <th>{b.bettor}</th>
                <th>{b.net}</th>
                <th>{b.won}</th>
                <th>{b.used}</th>
                <th>{b.bets}</th>
                <th>{b.wins}</th>
              </tr>
            </thead>
            <tbody>
              {data.bettors.map((x, i) => (
                <tr key={x.login}>
                  <td>{i + 1}</td>
                  <td>
                    <b>{x.name}</b>
                    {x.name.toLowerCase() !== x.login && <span className="muted"> @{x.login}</span>}
                  </td>
                  <td className={x.net >= 0 ? "gain" : "loss"}>
                    {x.net > 0 ? "+" : ""}
                    {points(x.net)}
                  </td>
                  <td>{points(x.pointsWon)}</td>
                  <td>{points(x.pointsUsed)}</td>
                  <td>{x.bets}</td>
                  <td>
                    <Bar value={x.bets ? x.wins / x.bets : 0} />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </>
      )}
    </div>
  );
}
