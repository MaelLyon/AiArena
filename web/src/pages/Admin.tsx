import { useCallback, useEffect, useRef, useState } from "react";
import "./admin.css";
import { copyText } from "../clipboard";
import type { BudgetStatus, StreamSound } from "../types";
import { ModelChip } from "../components/Common";
import { anyRoleLabel, gameModule } from "../games";
import { AdminEvals } from "./AdminEvals";
import { AdminReports } from "./AdminReports";
import { AdminMap } from "./AdminMap";
import { AdminHealth, unreadAlerts } from "./AdminHealth";
import { ShortCalendar } from "../components/ShortCalendar";

interface QueuedMatch {
  id: string;
  number: number;
  /** Played already, waiting for the channel; false: planned, not played yet. */
  ready: boolean;
  ranked: boolean;
  models: string[];
}

interface OnAirMatch {
  id: string;
  number: number;
  isReplay: boolean;
  status: "Idle" | "Live" | "Intermission";
  models: string[];
}

interface PlayingMatch {
  id: string;
  number: number;
  decisions: number;
  costUsd: number;
  startedAt?: string;
  models: string[];
}

interface AdminStatus {
  startMode: "continuous" | "on-demand";
  pending: number;
  maxPending: number;
  canAfford: boolean;
  budget: BudgetStatus;
  onAir?: OnAirMatch;
  playing?: PlayingMatch;
  queue: QueuedMatch[];
  stopped: StoppedMatch[];
  failed: FailedMatch[];
}

interface StoppedMatch {
  id: string;
  number: number;
  costUsd: number;
  maxCostUsd?: number;
  players: number;
  decisions: number;
  endedAt?: string;
  reason?: string | null;
}

interface FailedMatch {
  number: number;
  reason?: string | null;
  endedAt?: string;
}

/** A match stopped by its cost ceiling: resumes where it stopped, with a higher ceiling. */
function StoppedLine({ match, token, disabled, onDone }: { match: StoppedMatch; token: string; disabled: boolean; onDone: (message: string) => void }) {
  const [ceiling, setCeiling] = useState<number | "">(Math.ceil((match.costUsd * 2) * 10) / 10);
  const [sending, setSending] = useState(false);
  const resume = async () => {
    setSending(true);
    try {
      const response = await fetch(`/api/admin/matches/${match.id}/resume`, {
        method: "POST",
        headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
        body: JSON.stringify({ maxCostUsd: ceiling }),
      });
      const body = (await response.json().catch(() => ({}))) as { message?: string };
      onDone(response.ok ? `Partie #${match.number} reprend là où elle s'était arrêtée.` : (body.message ?? `${response.status}`));
    } catch (e) {
      onDone((e as Error).message);
    } finally {
      setSending(false);
    }
  };
  return (
    <div className="adm-row">
      <span className="adm-num">#{match.number}</span>
      <div className="adm-row-main">
        <Pill tone="warn">{match.reason?.startsWith("Modèle indisponible") ? "modèle indisponible" : "plafond atteint"}</Pill>
        <span className="muted">
          {match.players} joueurs · {match.decisions} décisions · {usd(match.costUsd)} / {usd(match.maxCostUsd ?? 0)}
        </span>
        {match.reason?.startsWith("Modèle indisponible") && <span className="muted">{match.reason}</span>}
      </div>
      <label className="adm-inline">
        Nouveau plafond
        <span className="adm-money">
          <input type="number" min={0.01} step={0.1} value={ceiling} onChange={(e) => setCeiling(e.target.value === "" ? "" : Number(e.target.value))} />$
        </span>
      </label>
      <button className="adm-btn primary" onClick={resume} disabled={disabled || sending || ceiling === "" || ceiling <= match.costUsd}>
        Reprendre
      </button>
    </div>
  );
}

interface MatchRequestResult {
  accepted: boolean;
  pending: number;
  message: string;
  number?: number;
}

interface RosterItem {
  model: string;
  weight: number;
  enabled: boolean;
  /** USD per million tokens; null when unknown (must then be given). */
  inputPerMTok?: number | null;
  outputPerMTok?: number | null;
}

interface ProviderModel {
  spec: string;
  id: string;
  inputPerMTok?: number | null;
  outputPerMTok?: number | null;
  /** Where the price comes from: "provider", "catalog" or "openrouter". */
  priceSource?: string | null;
}

const priceSources: Record<string, string> = { provider: "fournisseur", catalog: "catalogue", openrouter: "via OpenRouter" };

interface RosterView {
  entries: RosterItem[];
  providers: { name: string; keyConfigured: boolean }[];
  suggestions: string[];
  fromDatabase: boolean;
}

// The token stays in this tab only (sessionStorage): closing the tab forgets it.
export const TokenKey = "arena-admin-token";
/** Sent when the administrator signs in or out, so the site menu shows or hides its link. */
export const AdminSignInEvent = "arena-admin-sign-in";
const TabKey = "arena-admin-tab";

type AdminTab = "live" | "players" | "twitch" | "shorts" | "analysis" | "health" | "map";

async function call<T>(token: string, method: "GET" | "POST" | "DELETE", url: string): Promise<T> {
  const response = await fetch(url, { method, headers: { "X-Admin-Token": token } });
  if (response.status === 401) throw new Error("Jeton refusé.");
  if (response.status === 404) throw new Error("Administration désactivée sur ce serveur.");
  if (response.status === 429) throw new Error("Trop de tentatives : réessayez dans une minute.");
  if (!response.ok && response.status !== 409) throw new Error(`${response.status} ${response.statusText}`);
  if (response.status === 204) return undefined as T;
  return response.json() as Promise<T>;
}

interface BudgetLimits {
  monthlyUsd: number;
  dailyUsd: number | null;
  maxPerMatchUsd: number;
}

/**
 * The monthly, daily and per-match caps, saved on the server and applied at once; a match
 * already planned or playing keeps its own ceiling (raised from "Direct" when it stops).
 */
function BudgetEditor({ token, onSaved }: { token: string; onSaved: () => void }) {
  const [draft, setDraft] = useState<{ month: string; day: string; match: string }>();
  const [saved, setSaved] = useState<string>();
  const [error, setError] = useState<string>();
  const [sending, setSending] = useState(false);

  const show = (b: BudgetLimits) =>
    setDraft({ month: String(b.monthlyUsd), day: b.dailyUsd == null ? "" : String(b.dailyUsd), match: String(b.maxPerMatchUsd) });
  useEffect(() => {
    call<BudgetLimits>(token, "GET", "/api/admin/budget").then(show, (e: Error) => setError(e.message));
  }, [token]);

  const save = async () => {
    if (!draft) return;
    setSending(true);
    setError(undefined);
    setSaved(undefined);
    try {
      const response = await fetch("/api/admin/budget", {
        method: "PUT",
        headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
        body: JSON.stringify({
          monthlyUsd: Number(draft.month),
          dailyUsd: draft.day.trim() === "" ? null : Number(draft.day),
          maxPerMatchUsd: Number(draft.match),
        }),
      });
      if (response.status === 400) throw new Error(((await response.json()) as { message: string }).message);
      if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
      show((await response.json()) as BudgetLimits);
      setSaved("Plafonds enregistrés.");
      onSaved();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setSending(false);
    }
  };

  if (!draft) return error ? <p className="adm-alert danger">{error}</p> : <Empty>Chargement…</Empty>;
  const field = (key: "month" | "day" | "match", label: string, hint: string) => (
    <label className="adm-field">
      <span>{label}</span>
      <input type="number" min="0" step="0.05" value={draft[key]} placeholder={hint} onChange={(e) => setDraft({ ...draft, [key]: e.target.value })} />
    </label>
  );
  const invalid = [draft.month, draft.match].some((v) => v.trim() === "" || !(Number(v) >= 0)) || Number(draft.match) <= 0;
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Plafonds de dépense</h2>
          <p className="muted">
            En dollars. Une nouvelle partie ne démarre que si le budget du jour et du mois couvre son plafond. Une partie qui
            atteint son plafond s'arrête et se reprend depuis « Direct ».
          </p>
        </div>
      </header>
      <div className="adm-fields">
        {field("month", "Budget du mois", "30")}
        {field("day", "Budget du jour", "aucun")}
        {field("match", "Plafond par partie", "0.50")}
      </div>
      {error && <p className="adm-alert danger">{error}</p>}
      {saved && <p className="adm-alert">{saved}</p>}
      <div className="adm-actions">
        <button className="adm-btn primary" onClick={save} disabled={sending || invalid}>
          Enregistrer
        </button>
      </div>
    </section>
  );
}

/** Saves the roster; the server answers 400 with the reason when it refuses it. */
async function saveRoster(token: string, entries: RosterItem[]): Promise<RosterView> {
  const response = await fetch("/api/admin/roster", {
    method: "PUT",
    headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
    body: JSON.stringify(entries),
  });
  if (response.status === 400) throw new Error(((await response.json()) as { message: string }).message);
  if (response.status === 401) throw new Error("Jeton refusé.");
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
  return response.json() as Promise<RosterView>;
}

/**
 * The models that may take a seat. Edited locally, then saved in one go: the server checks
 * the keys and prices, and the change applies to the next planned match.
 */
function RosterEditor({ token }: { token: string }) {
  const [view, setView] = useState<RosterView>();
  const [entries, setEntries] = useState<RosterItem[]>([]);
  const [provider, setProvider] = useState("");
  const [models, setModels] = useState<ProviderModel[]>();
  const [filter, setFilter] = useState("");
  const [listing, setListing] = useState(false);
  const [note, setNote] = useState<string>();
  const [saving, setSaving] = useState(false);

  const load = useCallback(async () => {
    try {
      const roster = await call<RosterView>(token, "GET", "/api/admin/roster");
      setView(roster);
      setEntries(roster.entries);
    } catch (e) {
      setNote((e as Error).message);
    }
  }, [token]);

  useEffect(() => {
    load();
  }, [load]);

  if (!view) return note ? <p className="warn">{note}</p> : null;

  const keyed = new Map(view.providers.map((p) => [p.name, p.keyConfigured]));
  const hasKey = (model: string) => model === "random" || keyed.get(model.split(":")[0]) === true;
  const total = entries.filter((e) => e.enabled && e.weight > 0).reduce((sum, e) => sum + e.weight, 0);
  const share = (e: RosterItem) => (e.enabled && e.weight > 0 && total > 0 ? `${Math.round((100 * e.weight) / total)} %` : "–");
  const changed = JSON.stringify(entries) !== JSON.stringify(view.entries);
  const update = (index: number, patch: Partial<RosterItem>) =>
    setEntries(entries.map((e, i) => (i === index ? { ...e, ...patch } : e)));
  const inRoster = (spec: string) => entries.some((e) => e.model.toLowerCase() === spec.toLowerCase());
  const missingPrice = entries.some(
    (e) => e.enabled && e.model !== "random" && (e.inputPerMTok == null || e.outputPerMTok == null || e.inputPerMTok <= 0 || e.outputPerMTok <= 0),
  );
  const price = (v?: number | null) => (v == null ? "?" : `${v} $`);

  const pick = async (name: string) => {
    setProvider(name);
    setModels(undefined);
    setFilter("");
    if (!name || name === "random") return;
    setListing(true);
    try {
      const response = await fetch(`/api/admin/models/${encodeURIComponent(name)}`, { headers: { "X-Admin-Token": token } });
      if (!response.ok) throw new Error(((await response.json().catch(() => ({}))) as { message?: string }).message ?? `${response.status}`);
      setModels((await response.json()) as ProviderModel[]);
    } catch (e) {
      setNote((e as Error).message);
    } finally {
      setListing(false);
    }
  };
  const add = (item: RosterItem) => setEntries([...entries, item]);
  const shown = (models ?? []).filter((m) => !inRoster(m.spec) && m.id.toLowerCase().includes(filter.trim().toLowerCase()));

  const save = async () => {
    setSaving(true);
    try {
      const roster = await saveRoster(token, entries);
      setView(roster);
      setEntries(roster.entries);
      setNote("Enregistré : vaut dès la prochaine partie planifiée.");
    } catch (e) {
      setNote((e as Error).message);
    } finally {
      setSaving(false);
    }
  };

  return (
    <>
      <section className="adm-card">
        <header className="adm-card-head">
          <div>
            <h2>Modèles en jeu</h2>
            <p className="muted">
              Chaque place est tirée au hasard selon les poids. « random » est un joueur simulé, gratuit.
              {view.fromDatabase ? "" : " Réglages actuels : ceux du fichier de configuration."}
            </p>
          </div>
          <div className="adm-actions">
            <button className="adm-btn ghost" onClick={() => setEntries(view.entries)} disabled={saving || !changed}>
              Annuler
            </button>
            <button className="adm-btn primary" onClick={save} disabled={saving || !changed || missingPrice}>
              Enregistrer
            </button>
          </div>
        </header>
        {missingPrice && <p className="adm-alert warn">Prix manquant : indiquez-le en $ par million de tokens (voir le site du fournisseur).</p>}
        {note && <p className="adm-alert">{note}</p>}
        <div className="adm-table-wrap">
          <table className="adm-table">
            <thead>
              <tr>
                <th>Actif</th>
                <th>Modèle</th>
                <th>Poids</th>
                <th>Part</th>
                <th>Entrée $/M</th>
                <th>Sortie $/M</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {entries.map((e, i) => (
                <tr key={e.model} className={e.enabled ? "" : "off"}>
                  <td>
                    <label className="adm-switch">
                      <input type="checkbox" checked={e.enabled} onChange={(ev) => update(i, { enabled: ev.target.checked })} />
                      <span />
                    </label>
                  </td>
                  <td>
                    <ModelChip model={e.model} />
                    {!hasKey(e.model) && <Pill tone="danger">pas de clé</Pill>}
                  </td>
                  <td>
                    <input
                      className="adm-num-input"
                      type="number"
                      min={0}
                      max={100}
                      step={0.5}
                      value={e.weight}
                      onChange={(ev) => update(i, { weight: Number(ev.target.value) })}
                    />
                  </td>
                  <td>
                    <div className="adm-share">
                      <span>{share(e)}</span>
                      <i style={{ width: e.enabled && total > 0 ? `${(100 * e.weight) / total}%` : 0 }} />
                    </div>
                  </td>
                  {e.model === "random" ? (
                    <td colSpan={2} className="muted">
                      gratuit
                    </td>
                  ) : (
                    <>
                      <td>
                        <input
                          type="number"
                          min={0}
                          step={0.01}
                          className={`adm-num-input${e.inputPerMTok == null ? " missing" : ""}`}
                          value={e.inputPerMTok ?? ""}
                          placeholder="?"
                          onChange={(ev) => update(i, { inputPerMTok: ev.target.value === "" ? null : Number(ev.target.value) })}
                        />
                      </td>
                      <td>
                        <input
                          type="number"
                          min={0}
                          step={0.01}
                          className={`adm-num-input${e.outputPerMTok == null ? " missing" : ""}`}
                          value={e.outputPerMTok ?? ""}
                          placeholder="?"
                          onChange={(ev) => update(i, { outputPerMTok: ev.target.value === "" ? null : Number(ev.target.value) })}
                        />
                      </td>
                    </>
                  )}
                  <td>
                    <button className="adm-icon" onClick={() => setEntries(entries.filter((_, j) => j !== i))} title="Retirer ce modèle" aria-label="Retirer">
                      ✕
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <section className="adm-card">
        <header className="adm-card-head">
          <div>
            <h2>Ajouter un modèle</h2>
            <p className="muted">Choisissez un fournisseur : sa liste de modèles est demandée en direct.</p>
          </div>
        </header>
        <div className="adm-providers">
          <button className={`adm-provider${provider === "random" ? " on" : ""}`} onClick={() => pick("random")}>
            <ModelChip model="random" />
          </button>
          {view.providers.map((p) => (
            <button
              key={p.name}
              className={`adm-provider${provider === p.name ? " on" : ""}`}
              disabled={!p.keyConfigured}
              onClick={() => pick(p.name)}
              title={p.keyConfigured ? `Lister les modèles ${p.name}` : `Pas de clé ${p.name} sur ce serveur`}
            >
              <span>{p.name}</span>
              <Pill tone={p.keyConfigured ? "good" : "muted"}>{p.keyConfigured ? "clé ✓" : "pas de clé"}</Pill>
            </button>
          ))}
        </div>
        {provider === "random" && (
          <p>
            <button className="adm-btn primary" disabled={inRoster("random")} onClick={() => add({ model: "random", weight: 1, enabled: true })}>
              {inRoster("random") ? "Déjà en jeu" : "Ajouter le joueur simulé"}
            </button>
          </p>
        )}
        {listing && <p className="muted">Liste demandée au fournisseur…</p>}
        {models && (
          <>
            <input className="adm-search" value={filter} onChange={(e) => setFilter(e.target.value)} placeholder={`Filtrer ${models.length} modèles…`} />
            <div className="adm-models">
              {shown.length === 0 && <p className="muted">Aucun modèle à ajouter.</p>}
              {shown.map((m) => (
                <div key={m.spec} className="adm-model">
                  <code>{m.id}</code>
                  <span className="muted">
                    {price(m.inputPerMTok)} · {price(m.outputPerMTok)}
                    {m.priceSource ? ` (${priceSources[m.priceSource] ?? m.priceSource})` : " (prix à saisir)"}
                  </span>
                  <button
                    className="adm-btn small"
                    onClick={() =>
                      add({ model: m.spec, weight: 1, enabled: true, inputPerMTok: m.inputPerMTok ?? null, outputPerMTok: m.outputPerMTok ?? null })
                    }
                  >
                    Ajouter
                  </button>
                </div>
              ))}
            </div>
          </>
        )}
      </section>
    </>
  );
}

interface SetupInfo {
  minPlayers: number;
  maxPlayers: number;
  /** Configured cost ceiling of a match, and the highest one that may be set. */
  maxCostUsd: number;
  maxCeilingUsd: number;
  /** Languages drawn from (the first is the site's), and all the players can write in. */
  languages: string[];
  knownLanguages: string[];
  /** Configured values of the options that can be changed per match ("true"/"false", or a number). */
  options: Record<string, string | null>;
  /** The game of the next matches: its module draws the options form. */
  gameType: string;
}

const languageNames: Record<string, string> = { fr: "français", en: "anglais", es: "espagnol", de: "allemand", it: "italien", pt: "portugais" };

/**
 * Sets up the next match: number of players, the AI of each seat, the roles. Anything left
 * on "au hasard" is drawn as usual, from the roster weights.
 */
function MatchSetupForm({ token, disabled, onQueued, onLaunched }: {
  token: string;
  disabled: boolean;
  onQueued: (message: string) => void;
  /** The match joined the queue: the form has done its work. */
  onLaunched: () => void;
}) {
  const [info, setInfo] = useState<SetupInfo>();
  const [models, setModels] = useState<string[]>([]);
  const [players, setPlayers] = useState<number | "">("");
  const [seats, setSeats] = useState<string[]>([]);
  const [gameOptions, setGameOptions] = useState<Record<string, string>>({});
  const [sending, setSending] = useState(false);
  const [ceiling, setCeiling] = useState<number | "">("");
  const [language, setLanguage] = useState("");

  useEffect(() => {
    (async () => {
      try {
        const [setup, roster] = await Promise.all([
          call<SetupInfo>(token, "GET", "/api/admin/setup"),
          call<RosterView>(token, "GET", "/api/admin/roster"),
        ]);
        setInfo(setup);
        setCeiling(setup.maxCostUsd);
        setModels(roster.entries.map((e) => e.model));
      } catch (e) {
        onQueued((e as Error).message);
      }
    })();
  }, [token, onQueued]);

  if (!info) return null;
  const game = gameModule(info.gameType);

  const choosePlayers = (value: string) => {
    const count = value === "" ? "" : Number(value);
    setPlayers(count);
    setSeats(count === "" ? [] : Array.from({ length: count }, (_, i) => seats[i] ?? ""));
  };

  const launch = async (custom: boolean) => {
    setSending(true);
    try {
      const options = custom ? gameOptions : {};
      const body = custom
        ? {
            players: players === "" ? null : players,
            seats: players === "" ? null : seats.map((s) => s || null),
            options,
            maxCostUsd: ceiling === "" ? null : ceiling,
            language: language || null,
          }
        : undefined;
      const response = await fetch("/api/admin/matches", {
        method: "POST",
        headers: { "X-Admin-Token": token, ...(body ? { "Content-Type": "application/json" } : {}) },
        body: body ? JSON.stringify(body) : undefined,
      });
      const result = (await response.json().catch(() => ({}))) as Partial<MatchRequestResult>;
      const accepted = response.ok && result.accepted;
      onQueued(accepted ? `Partie #${result.number} ajoutée à la file.` : (result.message ?? `${response.status}`));
      if (accepted) onLaunched();
    } catch (e) {
      onQueued((e as Error).message);
    } finally {
      setSending(false);
    }
  };

  const counts = Array.from({ length: info.maxPlayers - info.minPlayers + 1 }, (_, i) => info.minPlayers + i);
  const invalidCeiling = ceiling !== "" && (ceiling <= 0 || ceiling > info.maxCeilingUsd);
  return (
    <div className="adm-setup">
      <div className="adm-fields">
        <label className="adm-field">
          <span>Joueurs</span>
          <select value={players} onChange={(e) => choosePlayers(e.target.value)}>
            <option value="">au hasard</option>
            {counts.map((n) => (
              <option key={n} value={n}>
                {n}
              </option>
            ))}
          </select>
        </label>
        <label className="adm-field">
          <span>Langue</span>
          <select value={language} onChange={(e) => setLanguage(e.target.value)}>
            <option value="">selon la config ({info.languages.join(", ")})</option>
            {info.knownLanguages.map((l) => (
              <option key={l} value={l}>
                {languageNames[l] ?? l}
              </option>
            ))}
          </select>
        </label>
        <label className="adm-field">
          <span>Plafond de coût</span>
          <span className="adm-money">
            <input
              type="number"
              min={0.01}
              max={info.maxCeilingUsd}
              step={0.1}
              value={ceiling}
              className={invalidCeiling ? "missing" : ""}
              onChange={(e) => setCeiling(e.target.value === "" ? "" : Number(e.target.value))}
            />
            $
          </span>
          <small className="muted">
            Arrêt si atteint. Défaut {info.maxCostUsd} $, max {info.maxCeilingUsd} $.
          </small>
        </label>
      </div>

      {seats.length > 0 && (
        <>
          <h3>Places</h3>
          <div className="adm-seats">
            {seats.map((model, i) => (
              <label key={i} className="adm-field">
                <span>Place {i + 1}</span>
                <select value={model} onChange={(e) => setSeats(seats.map((s, j) => (j === i ? e.target.value : s)))}>
                  <option value="">au hasard (selon les poids)</option>
                  {models.map((m) => (
                    <option key={m} value={m}>
                      {m}
                    </option>
                  ))}
                </select>
              </label>
            ))}
          </div>
        </>
      )}

      <h3>Règles du jeu</h3>
      <div className="adm-game-setup">
        {game?.Setup ? (
          <game.Setup options={info.options} players={players} onChange={setGameOptions} />
        ) : (
          <p className="muted">Pas d'options de partie pour le jeu « {info.gameType} ».</p>
        )}
      </div>

      <footer className="adm-setup-foot">
        <button className="adm-btn ghost" onClick={() => launch(false)} disabled={disabled || sending} title="Tout est tiré au hasard">
          Partie au hasard
        </button>
        <button className="adm-btn primary big" onClick={() => launch(true)} disabled={disabled || sending || invalidCeiling}>
          Lancer cette partie
        </button>
      </footer>
    </div>
  );
}

const usd = (value: number) => `${value.toFixed(2)} $`;

/** Model chips of a lineup, each model once with its seat count. */
function Lineup({ models }: { models: string[] }) {
  const counts = new Map<string, number>();
  models.forEach((m) => counts.set(m, (counts.get(m) ?? 0) + 1));
  return (
    <span className="adm-lineup">
      {[...counts].map(([model, count]) => (
        <span key={model}>
          <ModelChip model={model} />
          {count > 1 && <b>×{count}</b>}
        </span>
      ))}
    </span>
  );
}

type Tone = "live" | "good" | "warn" | "danger" | "muted" | "info";

function Pill({ tone = "muted", children }: { tone?: Tone; children: React.ReactNode }) {
  return <span className={`adm-pill ${tone}`}>{children}</span>;
}

/** Spent against a limit, as a bar that warms up as it fills. */
function Meter({ label, spent, limit }: { label: string; spent: number; limit?: number | null }) {
  const ratio = limit ? Math.min(1, spent / limit) : 0;
  const tone = ratio >= 0.9 ? "danger" : ratio >= 0.7 ? "warn" : "good";
  return (
    <div className="adm-tile">
      <span className="adm-tile-label">{label}</span>
      <span className="adm-tile-value">
        {usd(spent)}
        {limit != null && <small> / {usd(limit)}</small>}
      </span>
      {limit != null && (
        <div className={`adm-meter ${tone}`}>
          <i style={{ width: `${ratio * 100}%` }} />
        </div>
      )}
    </div>
  );
}

function Empty({ children }: { children: React.ReactNode }) {
  return <p className="adm-empty">{children}</p>;
}

function minutesSince(iso?: string) {
  if (!iso) return "";
  const minutes = Math.max(0, Math.round((Date.now() - new Date(iso).getTime()) / 60000));
  return minutes < 1 ? "à l'instant" : `depuis ${minutes} min`;
}

/** Bets of the channel on Twitch: whether they run, and the last ones. */
interface BetRecord {
  id: number;
  matchNumber: number;
  title: string;
  outcomes: { id: string; label: string }[];
  state: "Open" | "Resolved" | "Refunded" | "Failed";
  winner?: string;
  error?: string;
  openedAt: string;
}

interface BettingStatus {
  enabled: boolean;
  platform: string;
  platformConfigured: boolean;
  window: string;
  onReplays: boolean;
  videoDelay: string;
  recent: BetRecord[];
  /** Why this instance never bets (uat). */
  unavailable?: string | null;
  /** Share of matches with short bets while they air instead of the bet on the winner. */
  sideBetsShare?: number;
}

const betStates: Record<BetRecord["state"], string> = {
  Open: "ouvert",
  Resolved: "gagnant payé",
  Refunded: "remboursé",
  Failed: "échec",
};

interface TwitchStatus {
  clientConfigured: boolean;
  redirectConfigured: boolean;
  connected: boolean;
  login?: string | null;
  /** Rights the site asks for that the grant lacks: connect again to give them. */
  missingScopes?: string[] | null;
}

/** What each Twitch right is for, in the administration. */
const scopeUses: Record<string, string> = {
  "channel:manage:predictions": "prédictions",
  "channel:manage:broadcast": "titre du stream",
  "user:read:chat": "lire les commandes du chat",
  "user:write:chat": "répondre dans le chat",
  "channel:manage:redemptions": "récompenses de points de chaîne",
  "clips:edit": "clips des moments forts",
  "moderator:read:followers": "remerciements des followers",
  "channel:manage:schedule": "planning des directs",
};

/** The channel's account: the broadcaster connects it on Twitch, the server keeps the grant. Lists what each right serves. */
function TwitchConnect({ token }: { token: string }) {
  const [status, setStatus] = useState<TwitchStatus>();
  const [error, setError] = useState<string>();
  const [pasted, setPasted] = useState("");
  const [waiting, setWaiting] = useState(false);
  useEffect(() => {
    call<TwitchStatus>(token, "GET", "/api/admin/twitch").then(setStatus, (e: Error) => setError(e.message));
  }, [token]);
  // The return page may be blocked (a company network): the address it was given is enough.
  const complete = async () => {
    setError(undefined);
    const response = await fetch("/api/admin/twitch/complete", {
      method: "POST",
      headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
      body: JSON.stringify({ url: pasted }),
    });
    const body = (await response.json()) as TwitchStatus & { message?: string };
    if (response.ok) {
      setStatus(body);
      setPasted("");
      setWaiting(false);
    } else setError(body.message ?? `${response.status}`);
  };
  const connect = async () => {
    setError(undefined);
    const response = await fetch("/api/admin/twitch/connect", { method: "POST", headers: { "X-Admin-Token": token } });
    const body = (await response.json()) as { url?: string; message?: string };
    // In a new tab: if the return page is blocked, this page stays here to paste its address.
    if (body.url) {
      window.open(body.url, "_blank", "noopener");
      setWaiting(true);
    } else setError(body.message ?? `${response.status}`);
  };
  if (!status) return error ? <p className="adm-alert danger">{error}</p> : null;
  const missing = status.missingScopes ?? [];
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Compte de la chaîne</h2>
          <p className="muted">
            {status.connected
              ? `${status.login ? `${status.login} · ` : ""}chaque fonction marche dès que son droit est accordé.`
              : !status.clientConfigured
                ? "Renseigner TWITCH_CLIENT_ID et TWITCH_CLIENT_SECRET dans deploy/.env du serveur."
                : !status.redirectConfigured
                  ? "Renseigner TWITCH_REDIRECT_URI dans deploy/.env du serveur."
                  : "Se connecter avec le compte de la chaîne pour activer les fonctions ci-dessous."}
          </p>
        </div>
        <Pill tone={!status.connected ? "muted" : missing.length ? "warn" : "good"}>
          {!status.connected ? "non connecté" : missing.length ? "droits manquants" : "connecté"}
        </Pill>
      </header>
      <ul className="adm-rights">
        {Object.entries(scopeUses).map(([scope, use]) => {
          // Null: a token from the configuration, whose rights Twitch has not listed.
          const state = !status.connected ? "off" : status.missingScopes == null ? "unknown" : missing.includes(scope) ? "missing" : "granted";
          return (
            <li key={scope} className={state}>
              <span aria-hidden>{state === "granted" ? "✓" : state === "missing" ? "!" : "·"}</span>
              {use}
              {state === "missing" && <small>droit manquant</small>}
              {state === "unknown" && <small>droit non vérifié</small>}
            </li>
          );
        })}
      </ul>
      {status.connected && missing.length > 0 && (
        <p className="adm-alert warn">Cliquer sur « Reconnecter Twitch » avec le compte de la chaîne pour accorder les droits manquants.</p>
      )}
      {error && <p className="adm-alert danger">{error}</p>}
      <div className="adm-actions">
        <button
          className={`adm-btn${status.connected && !missing.length ? "" : " primary"}`}
          onClick={connect}
          disabled={!status.clientConfigured || !status.redirectConfigured}
        >
          {status.connected ? "Reconnecter Twitch" : "Connecter Twitch"}
        </button>
      </div>
      {waiting && (
        <div className="adm-paste">
          <label className="adm-field">
            <span>Adresse de retour</span>
            <input value={pasted} onChange={(e) => setPasted(e.target.value)} placeholder="https://…/twitch/callback?code=…&state=…" autoComplete="off" />
            <small className="muted">Après « Autoriser » sur Twitch : si la page de retour ne s'affiche pas, copier son adresse ici.</small>
          </label>
          <button className="adm-btn" onClick={complete} disabled={!pasted.includes("code=")}>
            Terminer la connexion
          </button>
        </div>
      )}
    </section>
  );
}

/** The Twitch video delay, for the bets and the clips, changed while the channel runs. */
function VideoDelay({ token, seconds, onSaved }: { token: string; seconds: number; onSaved: (status: BettingStatus) => void }) {
  const [value, setValue] = useState(String(seconds));
  const [error, setError] = useState<string>();
  const [saved, setSaved] = useState(false);
  useEffect(() => setValue(String(seconds)), [seconds]);
  const save = async () => {
    setError(undefined);
    setSaved(false);
    const response = await fetch("/api/admin/betting/delay", {
      method: "POST",
      headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
      body: JSON.stringify({ seconds: Number(value) }),
    });
    const body = (await response.json()) as BettingStatus & { message?: string };
    if (response.ok) {
      onSaved(body);
      setSaved(true);
    } else setError(body.message ?? `${response.status}`);
  };
  const changed = value !== String(seconds);
  return (
    <div className="adm-row">
      <div className="adm-row-main">
        <label className="adm-field">
          <span>Retard de la vidéo (s)</span>
          <input type="number" min={0} max={120} value={value} onChange={(e) => setValue(e.target.value)} />
          <small className="muted">
            Prédiction trop tôt : augmenter ; trop tard : baisser. Sert aussi aux clips. Le lecteur Twitch l'indique dans Paramètres,
            Avancé, Statistiques vidéo, « Latence au diffuseur ».
          </small>
        </label>
        {saved && !changed && <span className="muted">Enregistré : vaut dès la prochaine ouverture ou résolution.</span>}
        {error && <span className="adm-alert danger">{error}</span>}
      </div>
      <button className="adm-btn primary" onClick={save} disabled={!changed || value === ""}>
        Enregistrer
      </button>
    </div>
  );
}

/** Volumes of the stream's music and effects: the stream follows within 30 seconds, nothing restarts. */
function StreamSoundCard({ token }: { token: string }) {
  const [saved, setSaved] = useState<StreamSound>();
  const [value, setValue] = useState<StreamSound>();
  const [note, setNote] = useState<{ text: string; error?: boolean }>();
  useEffect(() => {
    call<StreamSound>(token, "GET", "/api/admin/stream-sound").then(
      (sound) => {
        setSaved(sound);
        setValue(sound);
      },
      (e: Error) => setNote({ text: e.message, error: true }),
    );
  }, [token]);
  const save = async () => {
    const response = await fetch("/api/admin/stream-sound", {
      method: "PUT",
      headers: { "X-Admin-Token": token, "Content-Type": "application/json" },
      body: JSON.stringify(value),
    });
    if (response.ok) {
      setSaved(value);
      setNote({ text: "Enregistré : le stream suit dans les 30 secondes." });
    } else setNote({ text: `Échec (${response.status}).`, error: true });
  };
  const slider = (key: keyof StreamSound, label: string) =>
    value && (
      <label className="adm-field">
        <span>
          {label} : {value[key] === 0 ? "coupé" : `${value[key]} %`}
        </span>
        <input type="range" min={0} max={100} step={5} value={value[key]} onChange={(e) => setValue({ ...value, [key]: Number(e.target.value) })} />
      </label>
    );
  const changed = !!value && (value.music !== saved?.music || value.effects !== saved?.effects);
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Son du stream</h2>
          <p className="muted">Musique de fond et bruitages, composés pour la chaîne : aucun droit d'auteur. À 0, le son est coupé.</p>
        </div>
      </header>
      <div className="adm-row">
        <div className="adm-row-main">
          {slider("music", "Musique")}
          {slider("effects", "Bruitages")}
          {note && !(changed && !note.error) && <span className={note.error ? "adm-alert danger" : "muted"}>{note.text}</span>}
        </div>
        <button className="adm-btn primary" onClick={save} disabled={!changed}>
          Enregistrer
        </button>
      </div>
    </section>
  );
}

/** Everything on the Twitch channel: its account first, then the bets. An instance kept off the channel (uat) shows only why. */
function TwitchPanel({ token }: { token: string }) {
  const [betting, setBetting] = useState<BettingStatus>();
  useEffect(() => {
    const load = () => call<BettingStatus>(token, "GET", "/api/admin/betting").then(setBetting, () => setBetting(undefined));
    load();
    const timer = setInterval(load, 10000);
    return () => clearInterval(timer);
  }, [token]);
  if (!betting) return <Empty>État de Twitch indisponible.</Empty>;
  if (betting.unavailable)
    return (
      <section className="adm-card">
        <header className="adm-card-head">
          <h2>Twitch</h2>
          <Pill>réservé à prd</Pill>
        </header>
        <p className="adm-alert">{betting.unavailable}</p>
      </section>
    );
  const toSeconds = (span: string) => Math.round(span.split(":").reduce((total, part) => total * 60 + Number(part), 0));
  const seconds = toSeconds(betting.window);
  const delay = toSeconds(betting.videoDelay);
  const state = !betting.platformConfigured ? "off" : betting.enabled ? "on" : "paused";
  const tones: Record<BetRecord["state"], Tone> = { Open: "live", Resolved: "good", Refunded: "info", Failed: "danger" };
  return (
    <>
      <TwitchConnect token={token} />
      <section className="adm-card">
        <header className="adm-card-head">
          <div>
            <h2>Paris</h2>
            <p className="muted">
              Les spectateurs parient leurs points de chaîne sur le vainqueur pendant {seconds} s, dès qu'une partie passe à l'antenne
              {betting.onReplays ? ", rediffusions comprises" : " (pas sur les rediffusions)"}. La prédiction s'ouvre et se résout {delay} s
              après le site, quand la vidéo Twitch montre le début et la fin de la partie.
              {!!betting.sideBetsShare && (
                <>
                  {" "}
                  {Math.round(betting.sideBetsShare * 100)} % des parties remplacent ce pari par des prédictions courtes tirées au hasard
                  (qui sera voté, dévoré…), car Twitch n'en mène qu'une à la fois (réglage TWITCH_SIDE_BETS_SHARE).
                </>
              )}
            </p>
          </div>
          <Pill tone={state === "on" ? "good" : state === "paused" ? "warn" : "muted"}>
            {state === "on" ? "actif" : state === "paused" ? "désactivé" : "non configuré"}
          </Pill>
        </header>
        <VideoDelay token={token} seconds={delay} onSaved={setBetting} />
        {state === "paused" && <p className="adm-alert">Ajouter TWITCH_BETTING=true dans deploy/.env du serveur pour ouvrir les paris.</p>}
      </section>
      <StreamSoundCard token={token} />
      <section className="adm-card">
        <header className="adm-card-head">
          <h2>Derniers paris</h2>
        </header>
        {betting.recent.length === 0 && <Empty>Aucun pari pour l'instant.</Empty>}
        {betting.recent.map((bet) => (
          <div key={bet.id} className="adm-row">
            <span className="adm-num">#{bet.matchNumber}</span>
            <div className="adm-row-main">
              <Pill tone={tones[bet.state]}>{betStates[bet.state]}</Pill>
              <span>{bet.title}</span>
              {bet.winner && <strong>{bet.outcomes.find((o) => o.id === bet.winner)?.label ?? bet.winner}</strong>}
              {bet.error && <span className="muted">{bet.error}</span>}
            </div>
          </div>
        ))}
      </section>
    </>
  );
}

const AnalysisKey = "arena-admin-analysis";

/** What the matches teach: the evaluations and the reports, one at a time. */
function AnalysisPanel({ token }: { token: string }) {
  const [part, setPart] = useState(() => (sessionStorage.getItem(AnalysisKey) === "reports" ? "reports" : "evals"));
  const choose = (next: "evals" | "reports") => {
    sessionStorage.setItem(AnalysisKey, next);
    setPart(next);
  };
  return (
    <>
      <div className="adm-parts">
        <button className={`adm-btn small ${part === "evals" ? "primary" : "ghost"}`} aria-pressed={part === "evals"} onClick={() => choose("evals")}>
          Évaluations
        </button>
        <button className={`adm-btn small ${part === "reports" ? "primary" : "ghost"}`} aria-pressed={part === "reports"} onClick={() => choose("reports")}>
          Rapports
        </button>
      </div>
      {part === "evals" ? <AdminEvals token={token} /> : <AdminReports token={token} />}
    </>
  );
}

/** Operator page, not linked from the site: start a match when matches run on demand, skip the one on air. */
export function Admin() {
  const [token, setToken] = useState(() => sessionStorage.getItem(TokenKey) ?? "");
  const [draft, setDraft] = useState("");
  const [status, setStatus] = useState<AdminStatus>();
  const [message, setMessage] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [tab, setTab] = useState<AdminTab>(() => (sessionStorage.getItem(TabKey) as AdminTab) ?? "live");
  const [creating, setCreating] = useState(false);
  const chooseTab = (next: AdminTab) => {
    sessionStorage.setItem(TabKey, next);
    setTab(next);
  };

  // On a phone the tabs scroll sideways: the current one stays in sight.
  const strip = useRef<HTMLElement>(null);
  const loaded = !!status;
  useEffect(() => {
    const on = strip.current?.querySelector<HTMLElement>("[aria-selected=true]");
    if (strip.current && on) strip.current.scrollLeft = on.offsetLeft - (strip.current.clientWidth - on.offsetWidth) / 2;
  }, [tab, loaded]);

  // Back from Twitch ("Connect Twitch"): say how it went, on the Twitch tab.
  useEffect(() => {
    const [, query = ""] = location.hash.split("?");
    const result = new URLSearchParams(query).get("twitch");
    if (result === null) return;
    history.replaceState(null, "", "#/admin");
    sessionStorage.setItem(TabKey, "twitch");
    setTab("twitch");
    setMessage(result === "ok" ? "Compte Twitch connecté." : result);
  }, []);

  // Messages fade out on their own; a click closes them sooner.
  useEffect(() => {
    if (!message || !token) return;
    const timer = setTimeout(() => setMessage(undefined), 6000);
    return () => clearTimeout(timer);
  }, [message, token]);

  const refresh = useCallback(async () => {
    if (!token) return;
    try {
      setStatus(await call<AdminStatus>(token, "GET", "/api/admin/status"));
    } catch (e) {
      setStatus(undefined);
      setMessage((e as Error).message);
      if ((e as Error).message === "Jeton refusé.") {
        sessionStorage.removeItem(TokenKey);
        window.dispatchEvent(new Event(AdminSignInEvent));
        setToken("");
      }
    }
  }, [token]);

  useEffect(() => {
    refresh();
    const timer = setInterval(refresh, 5000);
    return () => clearInterval(timer);
  }, [refresh]);

  // Unread alerts, on the "Santé" tab: checked less often than the status.
  const [alerts, setAlerts] = useState(0);
  const countAlerts = useCallback(() => {
    if (token) unreadAlerts(token).then(setAlerts, () => undefined);
  }, [token]);
  useEffect(() => {
    countAlerts();
    const timer = setInterval(countAlerts, 60000);
    return () => clearInterval(timer);
  }, [countAlerts]);

  const queued = useCallback(
    (text: string) => {
      setMessage(text);
      refresh();
    },
    [refresh],
  );

  /** Runs an action; the server answers 204 when done, or a body explaining why not. */
  const act = async (method: "POST" | "DELETE", url: string, done: string, refused: string) => {
    setBusy(true);
    try {
      const result = await call<{ message: string } | undefined>(token, method, url);
      setMessage(result ? refused : done);
      await refresh();
    } catch (e) {
      setMessage((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const skip = () => act("POST", "/api/admin/skip", "Partie passée : la suivante arrive.", "Rien à l'antenne.");
  const stop = (m: PlayingMatch) =>
    act("POST", `/api/admin/matches/${m.id}/stop`, `Partie #${m.number} arrêtée : elle ne sera pas diffusée.`, "Cette partie est déjà terminée.");
  const remove = (m: QueuedMatch) =>
    act("DELETE", `/api/admin/matches/${m.id}`, `Partie #${m.number} retirée de la file.`, "Trop tard : cette partie n'est plus dans la file.");

  if (!token)
    return (
      <div className="adm adm-login">
        <form
          className="adm-card adm-login-card"
          onSubmit={(e) => {
            e.preventDefault();
            sessionStorage.setItem(TokenKey, draft);
            window.dispatchEvent(new Event(AdminSignInEvent));
            setToken(draft);
            setDraft("");
            setMessage(undefined);
          }}
        >
          <span className="adm-logo">◆</span>
          <h1>Console d'administration</h1>
          <p className="muted">Le jeton reste dans cet onglet et s'oublie à sa fermeture.</p>
          {message && <p className="adm-alert danger">{message}</p>}
          <input
            className="adm-search"
            type="password"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
            placeholder="Jeton d'administration"
            autoComplete="off"
            autoFocus
          />
          <button className="adm-btn primary big" type="submit" disabled={!draft}>
            Entrer
          </button>
        </form>
      </div>
    );

  const budget = status?.budget;
  const onAir = status?.onAir;
  const onDemand = status?.startMode === "on-demand";
  const tabs: { id: AdminTab; label: string; badge?: number }[] = [
    { id: "live", label: "Direct", badge: status ? status.queue.length + status.stopped.length : undefined },
    { id: "players", label: "Modèles et budget" },
    { id: "twitch", label: "Twitch" },
    { id: "shorts", label: "Shorts" },
    { id: "analysis", label: "Analyse" },
    { id: "health", label: "Santé", badge: alerts || undefined },
    { id: "map", label: "Carte" },
  ];
  const current = tabs.some((t) => t.id === tab) ? tab : "live";

  return (
    <div className="adm">
      <header className="adm-top">
        <div className="adm-title">
          <span className="adm-logo">◆</span>
          <div>
            <h1>Console</h1>
            {status && (
              <span className="muted">{onDemand ? "Parties sur demande" : "Parties en continu"}</span>
            )}
          </div>
        </div>
        <button
          className="adm-btn ghost small"
          onClick={() => {
            sessionStorage.removeItem(TokenKey);
        window.dispatchEvent(new Event(AdminSignInEvent));
            setToken("");
            setStatus(undefined);
            setMessage(undefined);
          }}
        >
          Se déconnecter
        </button>
      </header>

      {!status && <Empty>Chargement…</Empty>}
      {status && (
        <>
          <div className="adm-tiles">
            {budget && <Meter label="Ce mois" spent={budget.monthSpent} limit={budget.monthLimit} />}
            {budget && <Meter label="Aujourd'hui" spent={budget.daySpent} limit={budget.dayLimit} />}
            {budget && (
              <div className="adm-tile per-match">
                <span className="adm-tile-label">Plafond par partie</span>
                <span className="adm-tile-value">{usd(budget.maxPerMatch)}</span>
              </div>
            )}
            <div className="adm-tile">
              <span className="adm-tile-label">File</span>
              <span className="adm-tile-value">
                {status.queue.length}
                {onDemand && <small> · {status.pending}/{status.maxPending} à jouer</small>}
              </span>
              {!status.canAfford && <Pill tone="danger">budget insuffisant</Pill>}
            </div>
          </div>

          <nav className="adm-tabs" role="tablist" ref={strip}>
            {tabs.map((t) => (
              <button
                key={t.id}
                role="tab"
                aria-selected={current === t.id}
                className={current === t.id ? "on" : ""}
                onClick={() => chooseTab(t.id)}
              >
                {t.label}
                {t.badge ? <span className="adm-badge">{t.badge}</span> : null}
              </button>
            ))}
          </nav>

          {current === "live" && (
            <div className="adm-grid">
              <section className="adm-card">
                <header className="adm-card-head">
                  <h2>À l'antenne</h2>
                  {onAir && (
                    <Pill tone={onAir.status === "Intermission" ? "muted" : onAir.isReplay ? "info" : "live"}>
                      {onAir.status === "Intermission" ? "écran de fin" : onAir.isReplay ? "rediffusion" : "● en direct"}
                    </Pill>
                  )}
                </header>
                {onAir ? (
                  <div className="adm-row">
                    <span className="adm-num">#{onAir.number}</span>
                    <div className="adm-row-main">
                      <Lineup models={onAir.models} />
                    </div>
                    <button className="adm-btn" onClick={skip} disabled={busy} title="Termine la partie à l'antenne (résultat affiché) et passe à la suivante">
                      Passer ⏭
                    </button>
                  </div>
                ) : (
                  <Empty>Rien à l'antenne.</Empty>
                )}
              </section>

              <section className="adm-card">
                <header className="adm-card-head">
                  <div>
                    <h2>En cours de jeu</h2>
                    <p className="muted">Diffusée pendant qu'elle se joue, avec environ trois minutes de retard.</p>
                  </div>
                  {status.playing && <Pill tone="live">en jeu</Pill>}
                </header>
                {status.playing ? (
                  <div className="adm-row">
                    <span className="adm-num">#{status.playing.number}</span>
                    <div className="adm-row-main">
                      <span className="muted">
                        {status.playing.decisions} décisions · {usd(status.playing.costUsd)} · {minutesSince(status.playing.startedAt)}
                      </span>
                      <Lineup models={status.playing.models} />
                    </div>
                    <button className="adm-btn danger" onClick={() => stop(status.playing!)} disabled={busy} title="Arrête la partie : elle ne sera pas diffusée">
                      Arrêter
                    </button>
                  </div>
                ) : (
                  <Empty>Aucune partie en jeu.</Empty>
                )}
              </section>

              {status.stopped.length > 0 && (
                <section className="adm-card wide">
                  <header className="adm-card-head">
                    <h2>Arrêtées</h2>
                  </header>
                  {status.stopped.map((m) => (
                    <StoppedLine key={m.id} match={m} token={token} disabled={busy || !!status.playing} onDone={queued} />
                  ))}
                </section>
              )}

              {status.failed.length > 0 && (
                <section className="adm-card wide">
                  <header className="adm-card-head">
                    <h2>Bloquées (24 h)</h2>
                  </header>
                  {status.failed.map((m) => (
                    <div key={m.number} className="adm-row">
                      <span className="adm-num">#{m.number}</span>
                      <div className="adm-row-main">
                        <Pill tone="danger">non jouée</Pill>
                        <span className="muted">{m.reason}</span>
                      </div>
                    </div>
                  ))}
                </section>
              )}

              {onDemand && creating && (
                <section className="adm-card wide">
                  <header className="adm-card-head">
                    <div>
                      <h2>Nouvelle partie</h2>
                      <p className="muted">Ce qui reste « au hasard » est tiré selon les poids des modèles. Budgets du jour et du mois toujours appliqués.</p>
                    </div>
                    <div className="adm-actions">
                      <Pill tone={status.pending >= status.maxPending ? "warn" : "muted"}>
                        {status.pending}/{status.maxPending} à jouer
                      </Pill>
                      <button className="adm-btn ghost small" onClick={() => setCreating(false)}>
                        Fermer
                      </button>
                    </div>
                  </header>
                  {!status.canAfford && <p className="adm-alert danger">Budget insuffisant pour une partie.</p>}
                  <MatchSetupForm token={token} disabled={busy || !status.canAfford || status.pending >= status.maxPending} onQueued={queued} onLaunched={() => setCreating(false)} />
                </section>
              )}

              <section className="adm-card wide">
                <header className="adm-card-head">
                  <h2>File d'attente</h2>
                  {onDemand && !creating && (
                    <button className="adm-btn primary small" onClick={() => setCreating(true)}>
                      + Nouvelle partie
                    </button>
                  )}
                </header>
                {status.queue.length === 0 && <Empty>Aucune partie en attente.</Empty>}
                {status.queue.map((m) => (
                  <div key={m.id} className="adm-row">
                    <span className="adm-num">#{m.number}</span>
                    <div className="adm-row-main">
                      <Pill tone={m.ready ? "good" : "muted"}>{m.ready ? "jouée, attend sa diffusion" : "à jouer"}</Pill>
                      <Lineup models={m.models} />
                    </div>
                    <button
                      className="adm-btn ghost"
                      onClick={() => remove(m)}
                      disabled={busy}
                      title={m.ready ? "Ne sera pas diffusée (reste disponible en replay)" : "Supprimée sans être jouée"}
                    >
                      Retirer
                    </button>
                  </div>
                ))}
              </section>
            </div>
          )}

          {current === "players" && (
            <>
              <BudgetEditor token={token} onSaved={refresh} />
              <RosterEditor token={token} />
            </>
          )}
          {current === "twitch" && <TwitchPanel token={token} />}
          {current === "shorts" && (
            <>
              <ShortCalendar />
              <ShortScriptsPanel token={token} />
            </>
          )}
          {current === "analysis" && <AnalysisPanel token={token} />}
          {current === "health" && <AdminHealth token={token} onRead={countAlerts} />}
          {current === "map" && <AdminMap token={token} />}
        </>
      )}

      {message && (
        <div className="adm-toast" role="status" onClick={() => setMessage(undefined)}>
          {message}
        </div>
      )}
    </div>
  );
}

interface ScriptLine {
  label: string;
  phase: string;
  round: number;
  kind: string;
  speaker?: string | null;
  role?: string | null;
  model?: string | null;
  target?: string | null;
  targetRole?: string | null;
  text?: string | null;
  secret: boolean;
}

interface ShortScript {
  matchId: string;
  number: number;
  rank: number;
  title: string;
  setup?: string | null;
  caption: string;
  language: string;
  playedAt?: string | null;
  lines: ScriptLine[];
  moment: string;
  /** Everything seen in the moment's phase up to it (thoughts aside), to pick more lines from. */
  day: ScriptLine[];
}

/** The administration reads French: roles too, whatever language the players wrote in. */
const roleFr = (role: string) => anyRoleLabel(role, "fr");
const phaseLabel = (l: ScriptLine) => (l.phase === "night" ? `Nuit ${l.round}` : l.phase === "day" ? `Jour ${l.round}` : l.phase);
const shortModelName = (model?: string | null) => (model ? model.slice(model.indexOf(":") + 1).split("@")[0] : "");

/** A line of a scene in plain French, as a video maker reads it: who, with which role, did or said what. */
function scriptText(l: ScriptLine) {
  const who = l.speaker ? `${l.speaker}${l.role ? ` (${roleFr(l.role)})` : ""}` : "";
  const target = l.target ?? "";
  const reveal = l.targetRole ? ` : c'était ${roleFr(l.targetRole)}` : "";
  const said = l.text ? `« ${l.text} »` : "";
  switch (l.kind) {
    case "speech":
    case "mayor_candidate":
      return `${who} : ${said}`;
    case "wolf_message":
      return `${who}, dans le chat secret des loups : ${said}`;
    case "thought":
      return `${who} pense (en secret) : ${said}`;
    case "vote_cast":
      return `${who} vote contre ${target}`;
    case "mayor_vote_cast":
      return `${who} vote pour ${target} comme maire`;
    case "wolf_vote":
      return `${who} veut dévorer ${target}`;
    case "wolves_chose_victim":
      return `Les loups-garous attaquent ${target}`;
    case "player_eliminated":
      return `Le village élimine ${target}${reveal}`;
    case "player_killed":
      return `${target} est retrouvé·e mort·e au matin${reveal}`;
    case "hunter_shot":
      return `${who} abat ${target}${reveal}`;
    case "lover_died":
      return `${target} meurt de chagrin${reveal}`;
    case "seer_result":
      return `${who} sonde ${target} (${l.text ?? ""})`;
    case "doctor_protected":
      return `${who} protège ${target}`;
    case "game_ended":
      return `Fin de la partie (${l.text ?? ""})`;
    default:
      return [l.kind, who, target && `→ ${target}`, said].filter(Boolean).join(" ");
  }
}

/** The whole script as text, to paste where the video is made. */
function scriptCopy(script: ShortScript) {
  const cast = new Map<string, string>();
  for (const l of script.lines) {
    if (l.speaker && !cast.has(l.speaker)) cast.set(l.speaker, [l.role && roleFr(l.role), shortModelName(l.model)].filter(Boolean).join(", "));
    if (l.target && !cast.has(l.target) && l.targetRole) cast.set(l.target, roleFr(l.targetRole));
  }
  return [
    `TITRE : ${script.title}`,
    ...(script.setup ? [`CONTEXTE : ${script.setup}`] : []),
    "",
    "PERSONNAGES :",
    ...[...cast].map(([name, about]) => `- ${name}${about ? ` : ${about}` : ""}`),
    "",
    "SCÈNE :",
    ...script.lines.map((l) => `${l.label === script.moment ? ">> " : ""}[${phaseLabel(l)}] ${scriptText(l)}`),
    "",
    "LÉGENDE :",
    script.caption,
    "",
    `Revoir la partie : ${location.origin}/r/${script.matchId}`,
  ].join("\n");
}

/** The moment's whole phase as text: what was said and done, to pick more lines from. */
function dayCopy(script: ShortScript) {
  return script.day.map((l) => `${l.label === script.moment ? ">> " : ""}[${phaseLabel(l)}] ${scriptText(l)}`).join("\n");
}

/**
 * Scripts of shorts to make by hand: for each match played lately, the moments a model picked,
 * their scene quoted word for word from the match, a title and the text to post.
 */
function ShortScriptsPanel({ token }: { token: string }) {
  const [days, setDays] = useState(7);
  const [scripts, setScripts] = useState<ShortScript[]>();
  const [error, setError] = useState<string>();
  const [copied, setCopied] = useState<string>();
  // The browser refused to copy: the text is shown selected, to copy by hand.
  const [manual, setManual] = useState<{ key: string; text: string }>();
  const [asked, setAsked] = useState<Set<string>>(new Set());
  useEffect(() => {
    setScripts(undefined);
    call<ShortScript[]>(token, "GET", `/api/admin/short-scripts?days=${days}`).then(setScripts, (e: Error) => setError(e.message));
  }, [token, days]);
  const copy = async (key: string, text: string) => {
    if (await copyText(text)) {
      setManual(undefined);
      setCopied(key);
      setTimeout(() => setCopied(undefined), 2000);
    } else setManual({ key, text });
  };
  const again = (matchId: string) =>
    call<void>(token, "POST", `/api/admin/short-scripts/${matchId}/again`).then(
      () => setAsked((old) => new Set(old).add(matchId)),
      (e: Error) => setError(e.message),
    );
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Scripts de shorts</h2>
          <p className="muted">
            Après chaque partie, un petit modèle relit tout (messages, votes, pensées secrètes) et choisit les meilleurs moments pour une vidéo
            verticale de 30 s : un titre, une phrase de contexte, les lignes de la scène, citées mot pour mot depuis la partie, et une légende à
            publier. De quoi monter la vidéo à la main.
          </p>
        </div>
        <select value={days} onChange={(e) => setDays(Number(e.target.value))} aria-label="Période">
          <option value={1}>24 heures</option>
          <option value={7}>7 jours</option>
          <option value={30}>30 jours</option>
        </select>
      </header>
      {error && <p className="adm-alert danger">{error}</p>}
      {!scripts && !error && <Empty>Chargement…</Empty>}
      {scripts?.length === 0 && <Empty>Aucun script : les moments sont choisis quelques minutes après la fin de chaque partie jouée.</Empty>}
      {scripts?.map((script) => {
        const key = `${script.matchId}-${script.rank}`;
        return (
          <article key={key} className="adm-script">
            <header>
              <span className="adm-num">#{script.number}</span>
              <Pill tone={script.rank === 1 ? "good" : "muted"}>{script.rank === 1 ? "meilleur moment" : `moment ${script.rank}`}</Pill>
              <strong>{script.title}</strong>
            </header>
            {script.setup && <p className="muted">{script.setup}</p>}
            <ol className="adm-script-lines">
              {script.lines.map((l) => (
                <li key={l.label} className={`${l.label === script.moment ? "moment" : ""} ${l.secret ? "secret" : ""}`}>
                  <span className="adm-script-phase">{phaseLabel(l)}</span> {scriptText(l)}
                </li>
              ))}
            </ol>
            {script.day.length > 0 && (
              <details className="adm-script-day">
                <summary className="muted">
                  Toute la journée jusqu'au moment ({script.day.length} lignes, ★ déjà dans la scène)
                </summary>
                <ol className="adm-script-lines">
                  {script.day.map((l) => (
                    <li key={l.label} className={`${l.label === script.moment ? "moment" : ""} ${l.secret ? "secret" : ""}`}>
                      <span className="adm-script-phase">{script.lines.some((s) => s.label === l.label) ? "★" : ""}</span> {scriptText(l)}
                    </li>
                  ))}
                </ol>
              </details>
            )}
            <p>
              <span className="muted">Légende : </span>
              {script.caption}
            </p>
            <div className="adm-actions">
              <button className="adm-btn small primary" onClick={() => copy(key, scriptCopy(script))}>
                {copied === key ? "Copié" : "Copier le script"}
              </button>
              <button className="adm-btn small" onClick={() => copy(`${key}-c`, script.caption)}>
                {copied === `${key}-c` ? "Copiée" : "Copier la légende"}
              </button>
              {script.day.length > 0 && (
                <button className="adm-btn small" onClick={() => copy(`${key}-d`, dayCopy(script))}>
                  {copied === `${key}-d` ? "Copiée" : "Copier toute la journée"}
                </button>
              )}
              <a className="adm-btn small ghost" href={`#/replay/${script.matchId}`} target="_blank" rel="noreferrer">
                Revoir la partie
              </a>
              {script.rank === 1 && (
                <button className="adm-btn small ghost" onClick={() => again(script.matchId)} disabled={asked.has(script.matchId)}>
                  {asked.has(script.matchId) ? "Nouveau choix demandé" : "Rechoisir les moments"}
                </button>
              )}
            </div>
            {manual?.key.startsWith(key) && (
              <div className="adm-manual-copy">
                <p className="adm-alert warn">Ce navigateur refuse la copie automatique : le texte est sélectionné, copiez-le (Ctrl+C, ou appui long).</p>
                <textarea readOnly value={manual.text} rows={10} autoFocus onFocus={(e) => e.currentTarget.select()} />
              </div>
            )}
          </article>
        );
      })}
    </section>
  );
}
