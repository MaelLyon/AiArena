import { useEffect, useMemo, useState } from "react";
import "./reports.css";
import { ModelChip } from "../components/Common";
import { anyBehaviorLabel } from "../games";

// Reports: frozen figures over a period, against the period before and between versions of the
// code. Administration only, in French like the rest of it.

type Trend = "Unknown" | "Stable" | "Better" | "Worse" | "Up" | "Down";

interface Figure {
  key: string;
  value?: number | null;
  previous?: number | null;
  count: number;
  previousCount: number;
  trend: Trend;
  low?: number | null;
  high?: number | null;
}

interface ModelLine {
  model: string;
  simulated: boolean;
  games: number;
  wins: number;
  winRate?: number | null;
  low?: number | null;
  high?: number | null;
  previousWinRate?: number | null;
  previousGames: number;
  trend: Trend;
  mistakeRate?: number | null;
  invalidRate?: number | null;
  latencyMs?: number | null;
  costUsd: number;
  scenarioRate?: number | null;
  scenarioTrials: number;
}

interface VersionLine {
  id: string;
  subject?: string | null;
  committedAt?: string | null;
  firstMatchAt: string;
  lastMatchAt: string;
  matches: number;
  previous?: string | null;
  figures: Figure[];
}

interface SeriesPoint {
  start: string;
  matches: number;
  costUsd: number;
  mistakeRate?: number | null;
  invalidRate?: number | null;
  latencyMs?: number | null;
  scenarioRate?: number | null;
}

interface BehaviorChange {
  key: string;
  mistake: boolean;
  rate?: number | null;
  previousRate?: number | null;
  opportunities: number;
  previousOpportunities: number;
  trend: Trend;
}

interface Highlight {
  kind: string;
  tone: "good" | "bad" | "info" | "warn";
  key?: string | null;
  model?: string | null;
  version?: string | null;
  value?: number | null;
  previous?: number | null;
  count?: number | null;
}

interface ReportData {
  from: string;
  to: string;
  previousFrom: string;
  matches: number;
  previousMatches: number;
  decisions: number;
  costUsd: number;
  previousCostUsd: number;
  figures: Figure[];
  models: ModelLine[];
  versions: VersionLine[];
  seriesStep: "day" | "week";
  series: SeriesPoint[];
  behavior: BehaviorChange[];
  highlights: Highlight[];
}

interface Report {
  id: string;
  number: number;
  kind: string;
  title: string;
  from: string;
  to: string;
  createdAt: string;
  data: ReportData;
  summary?: string | null;
}

interface ReportSummary {
  id: string;
  number: number;
  kind: string;
  title: string;
  from: string;
  to: string;
  createdAt: string;
  matches: number;
  good: number;
  bad: number;
}

const kindLabel: Record<string, string> = { weekly: "hebdo", monthly: "mensuel", manual: "à la demande" };

/** How each key figure reads: name, what it measures, how to print a value. */
const figureInfo: Record<string, { label: string; hint: string; format: (v: number) => string }> = {
  mistakes: { label: "Erreurs de jeu", hint: "jouer contre son propre camp, par occasion", format: (v) => pct(v) },
  invalid: { label: "Réponses invalides", hint: "décisions avec au moins une réponse refusée", format: (v) => pct(v) },
  fallback: { label: "Coups de repli", hint: "décisions jouées au hasard faute de réponse valide", format: (v) => pct(v) },
  scenarios: { label: "Scénarios réussis", hint: "réponses attendues aux scénarios figés", format: (v) => pct(v) },
  latency: { label: "Temps de réponse", hint: "moyen par décision", format: (v) => `${(v / 1000).toFixed(1).replace(".", ",")} s` },
  cost: { label: "Coût par partie", hint: "parties avec au moins une IA", format: (v) => usd(v) },
};

function pct(v: number) {
  const p = v * 100;
  return `${p < 10 && p > 0 ? p.toFixed(1).replace(".", ",") : Math.round(p)} %`;
}
function usd(v: number) {
  return `${v < 1 ? v.toFixed(3).replace(".", ",") : v.toFixed(2).replace(".", ",")} $`;
}
const fmt = (key: string, v?: number | null) => (v == null ? "–" : (figureInfo[key]?.format(v) ?? String(v)));
const day = (iso: string, withYear = false) =>
  new Date(iso).toLocaleDateString("fr-FR", { day: "numeric", month: "short", ...(withYear ? { year: "numeric" } : {}), timeZone: "UTC" });
const behaviorName = (key: string) => anyBehaviorLabel(key)?.[0] ?? key;

const trendInfo: Record<Trend, { icon: string; label: string; tone: string }> = {
  Better: { icon: "▲", label: "mieux", tone: "good" },
  Worse: { icon: "▼", label: "moins bien", tone: "bad" },
  Up: { icon: "↗", label: "en hausse", tone: "info" },
  Down: { icon: "↘", label: "en baisse", tone: "info" },
  Stable: { icon: "=", label: "stable", tone: "muted" },
  Unknown: { icon: "·", label: "trop peu de données", tone: "muted" },
};

function TrendPill({ trend }: { trend: Trend }) {
  const t = trendInfo[trend];
  return (
    <span className={`rp-trend ${t.tone}`}>
      <b aria-hidden>{t.icon}</b> {t.label}
    </span>
  );
}

async function send<T>(token: string, method: "GET" | "POST" | "PUT" | "DELETE", url: string, body?: unknown): Promise<T> {
  const response = await fetch(url, {
    method,
    headers: { "X-Admin-Token": token, ...(body === undefined ? {} : { "Content-Type": "application/json" }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 401) throw new Error("Jeton refusé.");
  if (response.status === 204) return undefined as T;
  const json = await response.json().catch(() => ({}));
  if (!response.ok) throw new Error((json as { message?: string }).message ?? `${response.status} ${response.statusText}`);
  return json as T;
}

/** For a datetime-local field: the UTC time, written without its zone. */
const toField = (iso: string) => iso.slice(0, 16);
const fromField = (value: string) => `${value}:00Z`;

// ---- The administration tab ------------------------------------------------------------------

export function AdminReports({ token }: { token: string }) {
  const [reports, setReports] = useState<ReportSummary[]>();
  const [from, setFrom] = useState("");
  const [to, setTo] = useState("");
  const [settings, setSettings] = useState<{ weekly: boolean; monthly: boolean }>();
  const [message, setMessage] = useState<{ text: string; tone: string }>();
  const [busy, setBusy] = useState(false);

  const load = async () => {
    try {
      setReports(await send<ReportSummary[]>(token, "GET", "/api/admin/reports"));
      const period = await send<{ from: string; to: string }>(token, "GET", "/api/admin/reports/default-period");
      setFrom(toField(period.from));
      setTo(toField(period.to));
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };
  useEffect(() => {
    load();
    send<{ weekly: boolean; monthly: boolean }>(token, "GET", "/api/admin/reports/settings").then(setSettings).catch(() => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [token]);

  const generate = async () => {
    setBusy(true);
    try {
      const report = await send<Report>(token, "POST", "/api/admin/reports", { from: fromField(from), to: fromField(to) });
      location.hash = `#/report/${report.id}`;
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    } finally {
      setBusy(false);
    }
  };
  const saveSettings = async (next: { weekly: boolean; monthly: boolean }) => {
    setSettings(next);
    try {
      await send(token, "PUT", "/api/admin/reports/settings", next);
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };
  const remove = async (r: ReportSummary) => {
    if (!confirm(`Supprimer le rapport #${r.number} ?`)) return;
    await send(token, "DELETE", `/api/admin/reports/${r.id}`).catch(() => undefined);
    load();
  };

  return (
    <>
      <section className="adm-card wide">
        <header className="adm-card-head">
          <div>
            <h2>Nouveau rapport</h2>
            <p className="muted">
              Par défaut, la période qu'aucun rapport n'a encore couverte : de la fin du dernier jusqu'à maintenant. Heures en UTC. Le
              rapport est figé une fois fait.
            </p>
          </div>
        </header>
        <div className="adm-fields">
          <label className="adm-field">
            <span>Du (UTC)</span>
            <input type="datetime-local" value={from} onChange={(e) => setFrom(e.target.value)} />
          </label>
          <label className="adm-field">
            <span>Au (UTC)</span>
            <input type="datetime-local" value={to} onChange={(e) => setTo(e.target.value)} />
          </label>
        </div>
        {message && <p className={`adm-alert ${message.tone}`}>{message.text}</p>}
        <div className="adm-actions">
          <button className="adm-btn primary" onClick={generate} disabled={busy || !from || !to}>
            Générer
          </button>
        </div>
      </section>

      <section className="adm-card">
        <header className="adm-card-head">
          <div>
            <h2>Rapports automatiques</h2>
            <p className="muted">Faits un peu après la fin de chaque période (UTC), rattrapés si l'arène était arrêtée.</p>
          </div>
        </header>
        {settings && (
          <>
            <label className="adm-switch-line">
              <label className="adm-switch">
                <input type="checkbox" checked={settings.weekly} onChange={(e) => saveSettings({ ...settings, weekly: e.target.checked })} />
                <span />
              </label>
              Chaque semaine (lundi → dimanche)
            </label>
            <label className="adm-switch-line">
              <label className="adm-switch">
                <input type="checkbox" checked={settings.monthly} onChange={(e) => saveSettings({ ...settings, monthly: e.target.checked })} />
                <span />
              </label>
              Chaque mois (comparé au mois précédent, semaine par semaine)
            </label>
          </>
        )}
      </section>

      <section className="adm-card wide">
        <header className="adm-card-head">
          <div>
            <h2>Rapports</h2>
          </div>
        </header>
        {reports && reports.length === 0 && <p className="adm-empty">Aucun rapport pour l'instant.</p>}
        {reports && reports.length > 0 && (
          <div className="adm-table-wrap">
            <table className="adm-table">
              <thead>
                <tr>
                  <th>#</th>
                  <th>Rapport</th>
                  <th>Parties</th>
                  <th>Signaux</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {reports.map((r) => (
                  <tr key={r.id} className="eval-click" onClick={() => (location.hash = `#/report/${r.id}`)}>
                    <td className="adm-num">{r.number}</td>
                    <td>
                      <b>{r.title}</b> <span className="adm-pill muted">{kindLabel[r.kind] ?? r.kind}</span>
                      <div className="muted small">fait le {new Date(r.createdAt).toLocaleString("fr-FR")}</div>
                    </td>
                    <td>{r.matches}</td>
                    <td>
                      {r.good > 0 && <span className="rp-trend good">▲ {r.good}</span>} {r.bad > 0 && <span className="rp-trend bad">▼ {r.bad}</span>}
                      {r.good === 0 && r.bad === 0 && <span className="muted">–</span>}
                    </td>
                    <td>
                      <button
                        className="adm-icon"
                        title="Supprimer"
                        aria-label="Supprimer"
                        onClick={(e) => {
                          e.stopPropagation();
                          remove(r);
                        }}
                      >
                        ✕
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>
    </>
  );
}

// ---- The report itself -------------------------------------------------------------------------

export function ReportPage({ id }: { id: string }) {
  const token = sessionStorage.getItem("arena-admin-token");
  const [report, setReport] = useState<Report>();
  const [error, setError] = useState<string>();
  useEffect(() => {
    if (!token) return;
    send<Report>(token, "GET", `/api/admin/reports/${id}`)
      .then(setReport)
      .catch((e) => setError((e as Error).message));
  }, [token, id]);
  if (!token) return <div className="page empty">Connectez-vous à l'administration pour lire les rapports.</div>;
  if (error) return <div className="page empty">{error}</div>;
  if (!report) return <div className="page empty">Chargement…</div>;
  return <ReportView report={report} />;
}

function ReportView({ report }: { report: Report }) {
  const d = report.data;
  const [table, setTable] = useState(false);
  return (
    <div className="page rp">
      <nav className="rp-nav no-print">
        <a href="#/admin">← Administration</a>
        <button className="adm-btn ghost small" onClick={() => window.print()}>
          Imprimer / PDF
        </button>
      </nav>
      <header className="rp-head">
        <span className="rp-kind">
          Rapport #{report.number} · {kindLabel[report.kind] ?? report.kind}
        </span>
        <h1>{report.title}</h1>
        <p className="muted">
          {day(d.from, true)} → {day(new Date(new Date(d.to).getTime() - 1).toISOString(), true)} · comparé à la période du {day(d.previousFrom)} au{" "}
          {day(new Date(new Date(d.from).getTime() - 1).toISOString())}
        </p>
      </header>

      <div className="rp-overview">
        <Stat label="Parties" value={String(d.matches)} previous={String(d.previousMatches)} />
        <Stat label="Décisions" value={d.decisions.toLocaleString("fr-FR")} />
        <Stat label="Dépense" value={usd(d.costUsd)} previous={usd(d.previousCostUsd)} />
        <Stat label="Versions du code" value={String(d.versions.length)} />
      </div>

      <section className="rp-section">
        <h2>Points clés</h2>
        {report.summary && <p className="rp-summary">{report.summary}</p>}
        <ul className="rp-highlights">
          {keyPoints(d).map((k, i) => (
            <li key={i} className={k.tone}>
              <span className="rp-hl-icon" aria-hidden>
                {k.tone === "good" ? "▲" : k.tone === "bad" ? "▼" : k.tone === "warn" ? "!" : "i"}
              </span>
              <span>{k.text}</span>
            </li>
          ))}
          {d.highlights.length === 0 && <li className="info">Rien de notable : aucun écart au-delà du hasard.</li>}
        </ul>
      </section>

      <section className="rp-section">
        <h2>Chiffres clés</h2>
        <p className="muted small">Ce qui dépend de ton code, sur les places tenues par une IA. Flèche seulement si l'écart dépasse le hasard.</p>
        <div className="rp-figures">
          {d.figures.map((f) => (
            <FigureTile key={f.key} figure={f} series={seriesOf(f.key, d.series)} step={d.seriesStep} />
          ))}
        </div>
      </section>

      <section className="rp-section">
        <h2>Versions du code</h2>
        <p className="muted small">Chaque version qui a joué dans la période, comparée à celle d'avant (sur toutes leurs parties des deux périodes).</p>
        <Versions versions={d.versions} />
      </section>

      <section className="rp-section">
        <h2>Modèles</h2>
        <p className="muted small">
          Taux de victoire avec sa marge (95 %) ; le point gris est la période précédente. « Simulé » joue au hasard : c'est la référence à
          battre.
        </p>
        <WinRates models={d.models} />
      </section>

      <section className="rp-section">
        <h2>Au fil de la période</h2>
        <p className="muted small">{d.seriesStep === "day" ? "Jour par jour." : "Semaine par semaine."}</p>
        <div className="rp-multiples">
          <SeriesChart title="Parties" points={d.series} value={(p) => p.matches} format={(v) => String(v)} step={d.seriesStep} bars />
          <SeriesChart title="Erreurs de jeu" points={d.series} value={(p) => p.mistakeRate} format={pct} step={d.seriesStep} />
          <SeriesChart title="Réponses invalides" points={d.series} value={(p) => p.invalidRate} format={pct} step={d.seriesStep} />
          <SeriesChart title="Temps de réponse" points={d.series} value={(p) => p.latencyMs} format={(v) => fmt("latency", v)} step={d.seriesStep} />
        </div>
        <button className="adm-btn ghost small no-print" onClick={() => setTable(!table)}>
          {table ? "Masquer les données" : "Voir les données"}
        </button>
        {table && <SeriesTable points={d.series} step={d.seriesStep} />}
      </section>

      {d.behavior.length > 0 && (
        <section className="rp-section">
          <h2>Façon de jouer</h2>
          <p className="muted small">Part des occasions où le comportement se produit, IA seulement. Gris : période précédente ; bleu : cette période.</p>
          <Behavior changes={d.behavior} />
        </section>
      )}

      <footer className="rp-foot muted small">
        Méthode : un taux n'est comparé qu'avec au moins 30 occasions de chaque côté, une moyenne avec au moins 10 échantillons ; l'écart
        doit dépasser ce que le hasard explique (test à 95 %). Sinon « stable » ou « trop peu de données ». Rapport figé le{" "}
        {new Date(report.createdAt).toLocaleString("fr-FR")}.
      </footer>
    </div>
  );
}

function Stat({ label, value, previous }: { label: string; value: string; previous?: string }) {
  return (
    <div className="rp-stat">
      <span className="rp-stat-label">{label}</span>
      <span className="rp-stat-value">{value}</span>
      {previous !== undefined && <span className="muted small">avant : {previous}</span>}
    </div>
  );
}

/**
 * The key points, in few sentences: one per version and direction, one per direction for the
 * period, then the data warnings, the leader and what is missing.
 */
function keyPoints(d: ReportData): { tone: string; text: string }[] {
  const points: { tone: string; text: string }[] = [];
  const change = (h: Highlight) => {
    const key = h.key ?? "";
    if (h.kind === "behavior") return `${behaviorName(key).toLowerCase()} (${pct(h.previous ?? 0)} → ${pct(h.value ?? 0)})`;
    return `${(figureInfo[key]?.label ?? key).toLowerCase()} (${fmt(key, h.previous)} → ${fmt(key, h.value)})`;
  };
  const list = (items: string[]) => (items.length < 2 ? items.join("") : `${items.slice(0, -1).join(", ")} et ${items.at(-1)}`);
  const hs = d.highlights;

  for (const h of hs.filter((x) => x.kind === "few_data"))
    points.push({ tone: "warn", text: `Seulement ${h.count} partie${(h.count ?? 0) > 1 ? "s" : ""} avec des IA : les comparaisons restent fragiles.` });

  for (const v of d.versions) {
    for (const tone of ["good", "bad"] as const) {
      const mine = hs.filter((h) => h.kind === "version" && h.version === v.id && h.tone === tone);
      if (mine.length === 0) continue;
      points.push({
        tone,
        text: `Version ${v.id}${v.subject ? ` « ${v.subject} »` : ""}, comparée à ${v.previous} : ${tone === "good" ? "mieux" : "moins bien"} sur ${list(mine.map(change))}.`,
      });
    }
  }

  const period = hs.filter((h) => h.kind === "figure" || h.kind === "behavior");
  for (const tone of ["good", "bad"] as const) {
    const mine = period.filter((h) => h.tone === tone);
    if (mine.length) points.push({ tone, text: `${tone === "good" ? "Mieux" : "Moins bien"} que la période précédente : ${list(mine.map(change))}.` });
  }
  const style = period.filter((h) => h.tone === "info");
  if (style.length) points.push({ tone: "info", text: `Changements de style : ${list(style.map(change))}.` });

  for (const h of hs.filter((x) => x.kind === "best_model"))
    points.push({
      tone: h.tone,
      text:
        h.tone === "good"
          ? `${h.model} mène nettement : ${pct(h.value ?? 0)} de victoires sur ${h.count} parties.`
          : `${h.model} est en tête (${pct(h.value ?? 0)} de victoires sur ${h.count} parties), mais l'écart avec le suivant peut venir du hasard.`,
    });
  if (hs.some((h) => h.kind === "no_scenarios")) points.push({ tone: "info", text: "Aucune exécution des scénarios figés dans la période." });
  return points;
}

function seriesOf(key: string, series: SeriesPoint[]): (number | null | undefined)[] | undefined {
  switch (key) {
    case "mistakes":
      return series.map((p) => p.mistakeRate);
    case "invalid":
      return series.map((p) => p.invalidRate);
    case "latency":
      return series.map((p) => p.latencyMs);
    case "scenarios":
      return series.map((p) => p.scenarioRate);
    case "cost":
      return series.map((p) => (p.matches ? p.costUsd / p.matches : null));
    default:
      return undefined;
  }
}

function FigureTile({ figure, series, step }: { figure: Figure; series?: (number | null | undefined)[]; step: string }) {
  const info = figureInfo[figure.key];
  return (
    <div className={`rp-figure ${trendInfo[figure.trend].tone}`}>
      <div className="rp-figure-top">
        <span className="rp-stat-label">{info?.label ?? figure.key}</span>
        <TrendPill trend={figure.trend} />
      </div>
      <span className="rp-figure-value">{fmt(figure.key, figure.value)}</span>
      <span className="muted small">
        avant : {fmt(figure.key, figure.previous)}
        {figure.low != null && figure.high != null && figure.value != null && (
          <>
            {" "}
            · marge {fmt(figure.key, figure.low)}–{fmt(figure.key, figure.high)}
          </>
        )}
      </span>
      <span className="muted small">
        {info?.hint} · {figure.count.toLocaleString("fr-FR")} {figure.key === "latency" ? "places" : figure.key === "cost" ? "parties" : "occasions"}
      </span>
      {series && series.some((v) => v != null) && <Sparkline values={series} label={`${info?.label} ${step === "day" ? "par jour" : "par semaine"}`} />}
    </div>
  );
}

/** One series, no axes: the shape of the period. Gaps where there was no data. */
function Sparkline({ values, label }: { values: (number | null | undefined)[]; label: string }) {
  const w = 220;
  const h = 36;
  const nums = values.filter((v): v is number => v != null);
  const max = Math.max(...nums, 0);
  const min = Math.min(...nums, 0);
  const x = (i: number) => (values.length < 2 ? w / 2 : 4 + (i * (w - 8)) / (values.length - 1));
  const y = (v: number) => (max === min ? h / 2 : h - 4 - ((v - min) * (h - 8)) / (max - min));
  const segments: string[] = [];
  let current = "";
  values.forEach((v, i) => {
    if (v == null) {
      if (current) segments.push(current);
      current = "";
    } else current += `${current ? "L" : "M"}${x(i).toFixed(1)},${y(v).toFixed(1)}`;
  });
  if (current) segments.push(current);
  const last = values.map((v, i) => [v, i] as const).filter(([v]) => v != null).at(-1);
  return (
    <svg className="rp-spark" viewBox={`0 0 ${w} ${h}`} role="img" aria-label={label}>
      {segments.map((d, i) => (
        <path key={i} d={d} />
      ))}
      {last && <circle cx={x(last[1])} cy={y(last[0] as number)} r={3} />}
    </svg>
  );
}

function Versions({ versions }: { versions: VersionLine[] }) {
  if (versions.length === 0) return <p className="adm-empty">Aucune partie avec des IA dans la période.</p>;
  return (
    <ol className="rp-versions">
      {versions.map((v) => {
        const moved = v.figures.filter((f) => f.trend === "Better" || f.trend === "Worse");
        const unknown = v.figures.every((f) => f.trend === "Unknown");
        return (
          <li key={v.id}>
            <div className="rp-version-head">
              <code>{v.id === "?" ? "inconnue" : v.id}</code>
              <span className="rp-version-subject">{v.subject ?? (v.id === "dev" ? "serveur non déployé par les scripts" : "")}</span>
            </div>
            <div className="muted small">
              {v.matches} partie{v.matches > 1 ? "s" : ""} · du {day(v.firstMatchAt)} au {day(v.lastMatchAt)}
              {v.previous ? ` · comparée à ${v.previous}` : " · première version connue"}
            </div>
            {v.previous && (
              <div className="rp-version-figures">
                {moved.map((f) => (
                  <span key={f.key} className={`rp-trend ${trendInfo[f.trend].tone}`}>
                    <b aria-hidden>{trendInfo[f.trend].icon}</b> {figureInfo[f.key]?.label} {fmt(f.key, f.previous)} → {fmt(f.key, f.value)}
                  </span>
                ))}
                {moved.length === 0 && (
                  <span className="muted small">{unknown ? "Pas encore assez de parties pour comparer." : "Aucun écart au-delà du hasard."}</span>
                )}
              </div>
            )}
          </li>
        );
      })}
    </ol>
  );
}

/** Win rate per model: a bar with its 95 % margin, the previous period as a grey dot. */
function WinRates({ models }: { models: ModelLine[] }) {
  const [hover, setHover] = useState<string>();
  const rows = models.filter((m) => m.games > 0 || m.scenarioTrials > 0);
  if (rows.length === 0) return <p className="adm-empty">Aucun modèle dans la période.</p>;
  const scale = (v: number) => `${(v * 100).toFixed(2)}%`;
  return (
    <div className="rp-models">
      <div className="rp-models-head muted small">
        <span>Modèle</span>
        <span>Victoires</span>
        <span>Erreurs</span>
        <span>Invalides</span>
        <span>Scénarios</span>
        <span>Coût</span>
      </div>
      {rows.map((m) => (
        <div key={m.model} className={`rp-model${m.simulated ? " simulated" : ""}`} onMouseEnter={() => setHover(m.model)} onMouseLeave={() => setHover(undefined)}>
          <span>
            <ModelChip model={m.model} />
          </span>
          <span className="rp-bar-cell">
            {m.winRate != null ? (
              <>
                <span className="rp-bar-track">
                  <span className="rp-bar" style={{ width: scale(m.winRate) }} />
                  {m.low != null && m.high != null && <span className="rp-ci" style={{ left: scale(m.low), width: scale(m.high - m.low) }} />}
                  {m.previousWinRate != null && <span className="rp-prev" style={{ left: scale(m.previousWinRate) }} />}
                </span>
                <span className="rp-bar-label">
                  {pct(m.winRate)} <span className="muted">· {m.games}</span>
                </span>
              </>
            ) : (
              <span className="muted small">pas de partie</span>
            )}
            {hover === m.model && m.winRate != null && (
              <span className="rp-tip" role="tooltip">
                <b>{m.model}</b>
                <br />
                {m.wins} victoires sur {m.games} parties ({pct(m.winRate)})
                <br />
                marge : {pct(m.low ?? 0)} – {pct(m.high ?? 0)}
                <br />
                avant : {m.previousWinRate != null ? `${pct(m.previousWinRate)} sur ${m.previousGames}` : "–"} · {trendInfo[m.trend].label}
              </span>
            )}
          </span>
          <span>{m.simulated ? "–" : m.mistakeRate != null ? pct(m.mistakeRate) : "–"}</span>
          <span>{m.simulated ? "–" : m.invalidRate != null ? pct(m.invalidRate) : "–"}</span>
          <span>{m.scenarioRate != null ? `${pct(m.scenarioRate)} · ${m.scenarioTrials}` : "–"}</span>
          <span>{m.simulated ? "gratuit" : usd(m.costUsd)}</span>
        </div>
      ))}
    </div>
  );
}

/** One measure over the period, with a hover read-out. One chart per measure: never two scales. */
function SeriesChart({
  title,
  points,
  value,
  format,
  step,
  bars,
}: {
  title: string;
  points: SeriesPoint[];
  value: (p: SeriesPoint) => number | null | undefined;
  format: (v: number) => string;
  step: string;
  bars?: boolean;
}) {
  const [hover, setHover] = useState<number>();
  const w = 300;
  const h = 120;
  const pad = { l: 8, r: 8, t: 10, b: 22 };
  const values = points.map(value);
  const nums = values.filter((v): v is number => v != null);
  const max = Math.max(...nums, 0) || 1;
  const band = (w - pad.l - pad.r) / Math.max(points.length, 1);
  const cx = (i: number) => pad.l + band * (i + 0.5);
  const y = (v: number) => pad.t + (h - pad.t - pad.b) * (1 - v / max);
  const path = useMemo(() => {
    let d = "";
    let pen = false;
    values.forEach((v, i) => {
      if (v == null) pen = false;
      else {
        d += `${pen ? "L" : "M"}${cx(i).toFixed(1)},${y(v).toFixed(1)}`;
        pen = true;
      }
    });
    return d;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [values.join(","), max]);
  const label = (p: SeriesPoint) => (step === "day" ? new Date(p.start).toLocaleDateString("fr-FR", { weekday: "short", day: "numeric", timeZone: "UTC" }) : `sem. du ${day(p.start)}`);
  const empty = nums.length === 0;
  return (
    <figure className="rp-chart">
      <figcaption>
        {title}
        <span className="muted"> · max {empty ? "–" : format(Math.max(...nums))}</span>
      </figcaption>
      <svg
        viewBox={`0 0 ${w} ${h}`}
        role="img"
        aria-label={title}
        onMouseMove={(e) => {
          const box = e.currentTarget.getBoundingClientRect();
          const i = Math.floor((((e.clientX - box.left) / box.width) * w - pad.l) / band);
          setHover(i >= 0 && i < points.length ? i : undefined);
        }}
        onMouseLeave={() => setHover(undefined)}
      >
        <line className="rp-axis" x1={pad.l} x2={w - pad.r} y1={h - pad.b} y2={h - pad.b} />
        {bars
          ? values.map((v, i) =>
              v ? (
                <rect key={i} className="rp-col" x={cx(i) - Math.min(band * 0.35, 14)} width={Math.min(band * 0.7, 28)} y={y(v)} height={h - pad.b - y(v)} rx={3} />
              ) : null,
            )
          : (
            <>
              <path className="rp-line" d={path} />
              {values.map((v, i) => (v == null ? null : <circle key={i} className="rp-dot" cx={cx(i)} cy={y(v)} r={hover === i ? 5 : 3.5} />))}
            </>
          )}
        {points.map((p, i) =>
          i === 0 || i === points.length - 1 || points.length <= 8 ? (
            <text key={i} className="rp-tick" x={cx(i)} y={h - 6} textAnchor="middle">
              {step === "day" ? new Date(p.start).getUTCDate() : day(p.start)}
            </text>
          ) : null,
        )}
        {hover !== undefined && <line className="rp-cross" x1={cx(hover)} x2={cx(hover)} y1={pad.t} y2={h - pad.b} />}
        {empty && (
          <text className="rp-tick" x={w / 2} y={h / 2} textAnchor="middle">
            pas de données
          </text>
        )}
      </svg>
      {hover !== undefined && points[hover] && (
        <div className="rp-chart-tip">
          {label(points[hover])} : <b>{values[hover] == null ? "–" : format(values[hover] as number)}</b>
          {!bars && <span className="muted"> · {points[hover].matches} parties</span>}
        </div>
      )}
    </figure>
  );
}

function SeriesTable({ points, step }: { points: SeriesPoint[]; step: string }) {
  return (
    <div className="adm-table-wrap">
      <table className="adm-table rp-table">
        <thead>
          <tr>
            <th>{step === "day" ? "Jour" : "Semaine du"}</th>
            <th>Parties</th>
            <th>Dépense</th>
            <th>Erreurs</th>
            <th>Invalides</th>
            <th>Temps</th>
            <th>Scénarios</th>
          </tr>
        </thead>
        <tbody>
          {points.map((p) => (
            <tr key={p.start}>
              <td>{day(p.start, true)}</td>
              <td>{p.matches}</td>
              <td>{usd(p.costUsd)}</td>
              <td>{fmt("mistakes", p.mistakeRate)}</td>
              <td>{fmt("invalid", p.invalidRate)}</td>
              <td>{fmt("latency", p.latencyMs)}</td>
              <td>{fmt("scenarios", p.scenarioRate)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** Before → now per indicator, as a dumbbell on a shared 0–max scale. */
function Behavior({ changes }: { changes: BehaviorChange[] }) {
  const max = Math.max(0.05, ...changes.flatMap((c) => [c.rate ?? 0, c.previousRate ?? 0]));
  const scale = (v: number) => `${((v / max) * 100).toFixed(2)}%`;
  return (
    <div className="rp-behavior">
      <div className="rp-legend muted small">
        <span>
          <i className="rp-prev-dot" /> période précédente
        </span>
        <span>
          <i className="rp-now-dot" /> cette période
        </span>
      </div>
      {changes.map((c) => (
        <div key={c.key} className="rp-dumbbell">
          <span className="rp-dumbbell-label">
            {behaviorName(c.key)}
            {c.mistake && <span className="adm-pill warn">erreur</span>}
          </span>
          <span className="rp-dumbbell-track" title={`${pct(c.previousRate ?? 0)} (${c.previousOpportunities} occasions) → ${pct(c.rate ?? 0)} (${c.opportunities} occasions)`}>
            {c.previousRate != null && c.rate != null && (
              <span className="rp-dumbbell-link" style={{ left: scale(Math.min(c.rate, c.previousRate)), width: scale(Math.abs(c.rate - c.previousRate)) }} />
            )}
            {c.previousRate != null && <i className="rp-prev-dot" style={{ left: scale(c.previousRate) }} />}
            {c.rate != null && <i className="rp-now-dot" style={{ left: scale(c.rate) }} />}
          </span>
          <span className="rp-dumbbell-value">
            {c.rate != null ? pct(c.rate) : "–"} <TrendPill trend={c.trend} />
          </span>
        </div>
      ))}
    </div>
  );
}
