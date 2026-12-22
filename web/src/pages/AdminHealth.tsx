import { useCallback, useEffect, useMemo, useState } from "react";
import "./health.css";
import { ModelChip } from "../components/Common";
import type { BehaviorStats, StatsResponse } from "../types";
import { t } from "../i18n";

// Health of the arena: the alerts the checks raised (server: Monitoring/ArenaMonitor.cs) and the
// kinds of rejected answers by model (server: DecisionErrors), each cell opening its decisions.

type Severity = "Warning" | "Critical";
interface Alert {
  id: string;
  rule: string;
  model?: string | null;
  severity: Severity;
  title: string;
  detail: string;
  link?: string | null;
  createdAt: string;
  lastSeenAt: string;
  seen: number;
  acknowledgedAt?: string | null;
  active: boolean;
}
interface AlertsView {
  alerts: Alert[];
  unread: number;
  lastCheck?: string | null;
  discord: boolean;
}

const ErrorKeys = ["error_unreadable", "error_truncated", "error_illegal", "error_timeout", "error_provider", "error_refusal", "error_other"];
/** Short column heads; the full name and its explanation are in the tooltip. */
const shortHeads: Record<string, string> = {
  error_unreadable: "Illisible",
  error_truncated: "Coupée",
  error_illegal: "Interdit",
  error_timeout: "Délai",
  error_provider: "Fournisseur",
  error_refusal: "Refus",
  error_other: "Autre",
};
const periods = [
  { days: 1, label: "24 h" },
  { days: 7, label: "7 jours" },
  { days: 30, label: "30 jours" },
  { days: 0, label: "Tout" },
];

async function send<T>(token: string, method: "GET" | "POST", url: string, body?: unknown): Promise<T> {
  const response = await fetch(url, {
    method,
    headers: { "X-Admin-Token": token, ...(body === undefined ? {} : { "Content-Type": "application/json" }) },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  if (response.status === 401) throw new Error("Jeton refusé.");
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
  return response.json();
}

/** Unread alerts, for the tab's badge. */
export async function unreadAlerts(token: string): Promise<number> {
  return (await send<AlertsView>(token, "GET", "/api/admin/alerts?limit=1")).unread;
}

const when = (iso: string) =>
  new Date(iso).toLocaleString("fr-FR", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });

export function AdminHealth({ token, onRead }: { token: string; onRead?: () => void }) {
  const [view, setView] = useState<AlertsView>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [note, setNote] = useState<string>();

  const load = useCallback(() => send<AlertsView>(token, "GET", "/api/admin/alerts?limit=60").then(setView, (e: Error) => setError(e.message)), [token]);
  useEffect(() => {
    load();
    const timer = setInterval(load, 60000);
    return () => clearInterval(timer);
  }, [load]);

  const check = async () => {
    setBusy(true);
    try {
      const result = await send<{ new: number; view: AlertsView }>(token, "POST", "/api/admin/alerts/check");
      setView(result.view);
      setNote(result.new === 0 ? "Vérifié : aucune nouvelle alerte." : `Vérifié : ${result.new} nouvelle(s) alerte(s).`);
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };
  const read = async (id?: string) => {
    await send(token, "POST", "/api/admin/alerts/read", { id: id ?? null });
    await load();
    onRead?.();
  };

  // Still going first, then the critical ones, then the latest seen.
  const alerts = [...(view?.alerts ?? [])].sort(
    (a, b) =>
      Number(b.active) - Number(a.active) ||
      Number(b.severity === "Critical") - Number(a.severity === "Critical") ||
      b.lastSeenAt.localeCompare(a.lastSeenAt),
  );
  return (
    <>
      <section className="adm-card wide">
        <header className="adm-card-head">
          <div>
            <h2>Alertes</h2>
            <p className="muted">
              Vérifié tous les quarts d'heure, sans appel à un modèle : erreurs et replis en hausse, modèle qui ne répond plus, temps de
              réponse ou tokens qui grimpent, parties arrêtées, scénarios moins réussis à code égal. Les dernières 24 h sont comparées aux
              deux semaines d'avant.
            </p>
          </div>
          <div className="adm-actions">
            <button className="adm-btn small" onClick={check} disabled={busy}>
              {busy ? "Vérification…" : "Vérifier maintenant"}
            </button>
            {!!view?.unread && (
              <button className="adm-btn small ghost" onClick={() => read()}>
                Tout marquer comme lu
              </button>
            )}
          </div>
        </header>
        {error && <p className="adm-alert danger">{error}</p>}
        {note && <p className="adm-alert">{note}</p>}
        <p className="hl-meta muted">
          {view?.lastCheck ? `Dernière vérification : ${when(view.lastCheck)}` : "Pas encore de vérification depuis le démarrage."} ·{" "}
          {view?.discord ? "Les nouvelles alertes partent aussi sur Discord." : "Discord non relié (Monitoring__DiscordWebhookUrl) : les alertes restent ici."}
        </p>
        {view && alerts.length === 0 && <p className="adm-empty">Aucune alerte : tout va bien.</p>}
        <ul className="hl-alerts">
          {alerts.map((a) => (
            <li key={a.id} className={`hl-alert ${a.severity === "Critical" ? "critical" : "warning"} ${a.acknowledgedAt ? "read" : ""}`}>
              <span className="hl-icon" aria-hidden>
                {a.severity === "Critical" ? "▲" : "●"}
              </span>
              <div className="hl-body">
                <div className="hl-head">
                  <b>{a.title}</b>
                  <span className="hl-tags">
                    <span className="adm-pill">{a.severity === "Critical" ? "Critique" : "Attention"}</span>
                    {a.active ? <span className="adm-pill hl-live">En cours</span> : <span className="adm-pill">Plus constatée</span>}
                  </span>
                </div>
                <p>{a.detail}</p>
                <div className="hl-foot muted">
                  <span>
                    Depuis le {when(a.createdAt)}
                    {a.seen > 1 && ` · constatée ${a.seen} fois, la dernière le ${when(a.lastSeenAt)}`}
                  </span>
                  {a.link && <a href={a.link}>Voir les décisions</a>}
                  {!a.acknowledgedAt && (
                    <button className="adm-btn small ghost" onClick={() => read(a.id)}>
                      Lu
                    </button>
                  )}
                </div>
              </div>
            </li>
          ))}
        </ul>
      </section>
      <ErrorTable />
    </>
  );
}

/** Kinds of rejected answers by model: share of the decisions that met each one. */
function ErrorTable() {
  const [days, setDays] = useState(7);
  const [stats, setStats] = useState<StatsResponse>();
  const [error, setError] = useState<string>();
  useEffect(() => {
    setStats(undefined);
    fetch(`/api/stats${days ? `?days=${days}` : ""}`)
      .then((r) => (r.ok ? r.json() : Promise.reject(new Error(`${r.status} ${r.statusText}`))))
      .then(setStats, (e: Error) => setError(e.message));
  }, [days]);

  const labels = t().lists.errorKinds;
  const rows = useMemo(() => {
    const byModel = new Map<string, Map<string, BehaviorStats>>();
    for (const s of stats?.behavior ?? []) {
      if (s.role) continue;
      if (!byModel.has(s.model)) byModel.set(s.model, new Map());
      byModel.get(s.model)!.set(s.key, s);
    }
    return [...byModel.entries()]
      .map(([model, keys]) => ({ model, keys, decisions: keys.get("invalid_reply")?.opportunities ?? 0, invalid: keys.get("invalid_reply")?.rate ?? 0 }))
      .filter((r) => r.decisions > 0)
      .sort((a, b) => b.invalid - a.invalid || b.decisions - a.decisions);
  }, [stats]);
  // Shade scaled on the worst cell shown, so that small differences stay visible.
  const worst = Math.max(0.0001, ...rows.flatMap((r) => ErrorKeys.map((k) => r.keys.get(k)?.rate ?? 0)));
  const cases = (key: string, model: string) => `#/behavior/${key}?model=${encodeURIComponent(model)}${days ? `&days=${days}` : ""}`;
  const pct = (rate?: number) => (rate === undefined ? "–" : `${(rate * 100).toFixed(rate > 0 && rate < 0.1 ? 1 : 0)} %`);

  return (
    <section className="adm-card wide">
      <header className="adm-card-head">
        <div>
          <h2>Erreurs par modèle</h2>
          <p className="muted">
            Part des décisions où une réponse a été refusée, par type d'erreur. Une décision compte une fois par type rencontré, même
            corrigée au nouvel essai. Cliquer un chiffre ouvre les décisions concernées, avec le message exact et le replay.
          </p>
        </div>
        <div className="map-toggles" role="group" aria-label="Période">
          {periods.map((p) => (
            <button key={p.days} className={`adm-btn small ${days === p.days ? "primary" : ""}`} onClick={() => setDays(p.days)}>
              {p.label}
            </button>
          ))}
        </div>
      </header>
      {error && <p className="adm-alert danger">{error}</p>}
      {stats && rows.length === 0 && <p className="adm-empty">Aucune décision sur cette période.</p>}
      {rows.length > 0 && (
        <div className="adm-table-wrap">
          <table className="adm-table hl-errors">
            <thead>
              <tr>
                <th>Modèle</th>
                <th className="num">Décisions</th>
                <th className="num" title={t().lists.invalidTitle}>Invalides</th>
                <th className="num" title={t().lists.fallbackTitle}>Replis</th>
                {ErrorKeys.map((k) => (
                  <th key={k} className="num" title={`${labels[k][0]} : ${labels[k][1]}`}>
                    {shortHeads[k]}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((r) => (
                <tr key={r.model}>
                  <td>
                    <ModelChip model={r.model} />
                  </td>
                  <td className="num">{r.decisions}</td>
                  {["invalid_reply", "fallback"].map((k) => (
                    <td key={k} className="num">
                      <a href={cases(k, r.model)}>{pct(r.keys.get(k)?.rate)}</a>
                    </td>
                  ))}
                  {ErrorKeys.map((k) => {
                    const s = r.keys.get(k);
                    const rate = s?.rate ?? 0;
                    return (
                      <td key={k} className="num hl-cell" style={{ "--shade": rate > 0 ? 0.12 + 0.6 * (rate / worst) : 0 } as React.CSSProperties}>
                        {s && s.value > 0 ? (
                          <a href={cases(k, r.model)} title={`${s.value} décisions sur ${s.opportunities}`}>
                            {pct(rate)}
                          </a>
                        ) : (
                          <span className="muted">{s ? "0" : "–"}</span>
                        )}
                      </td>
                    );
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}
