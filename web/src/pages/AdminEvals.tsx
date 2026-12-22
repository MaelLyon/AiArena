import { useCallback, useEffect, useState } from "react";
import { ModelChip } from "../components/Common";

// Frozen scenarios and their runs: the administration screen (French only, like the rest of it).

type ScenarioStatus = "Draft" | "Validated" | "Discarded";

interface TextRule {
  enabled: boolean;
  mustContainAny?: string[] | null;
  mustNotContain?: string[] | null;
}

interface Expectation {
  actions?: string[] | null;
  acceptedTargets?: number[] | null;
  rejectedTargets?: number[] | null;
  text?: TextRule | null;
}

interface ModelResult {
  model: string;
  passed: number;
  total: number;
  scenarios: number;
  allPassed: number;
  anyPassed: number;
  costUsd: number;
}

interface GameAction {
  actor: number;
  kind: string;
  target?: number | null;
  text?: string | null;
}

interface Scenario {
  id: string;
  number: number;
  gameType: string;
  title: string;
  status: ScenarioStatus;
  expectation?: Expectation | null;
  expectedBy?: string | null;
  player: number;
  playerName: string;
  role?: string | null;
  decision: string;
  round: number;
  options: { kind: string; targets: number[]; text: string }[];
  seats: { seat: number; name: string }[];
  privateState: Record<string, string>;
  language: string;
  memory: string;
  sourceMatchId?: string | null;
  sourceMatchNumber?: number | null;
  sourceAction?: number | null;
  sourceModel?: string | null;
  sourceIndicator?: string | null;
  played?: GameAction | null;
  notes?: string | null;
  last: ModelResult[];
}

interface Prompt {
  system: string;
  history: string[];
  instruction: string;
}

type RunStatus = "Running" | "Completed" | "Stopped" | "Failed";

interface Run {
  id: string;
  number: number;
  status: RunStatus;
  trigger: string;
  models: string[];
  trials: number;
  scenarios: number;
  trialsPlanned: number;
  trialsDone: number;
  maxCostUsd: number;
  costUsd: number;
  startedAt: string;
  endedAt?: string | null;
  error?: string | null;
  results: ModelResult[];
}

interface Cell {
  scenarioId: string;
  number: number;
  title: string;
  model: string;
  passed: number;
  total: number;
}

interface Trial {
  index: number;
  scenarioNumber: number;
  model: string;
  trial: number;
  passed: boolean;
  reason: string;
  action?: GameAction | null;
  targetName?: string | null;
  thought?: string | null;
  errors: string[];
  attempts: number;
  costUsd: number;
  durationMs: number;
}

interface Settings {
  weekly: boolean;
  day: string;
  hourUtc: number;
  models: string[];
  trials: number;
  maxCostUsd: number;
}

/** The scenario to open when the administration loads (set by « Créer un scénario »). */
export const OpenScenarioKey = "arena-admin-scenario";

const usd = (value: number) => `${value.toFixed(value < 0.1 && value > 0 ? 4 : 2)} $`;
const percent = (passed: number, total: number) => (total ? `${Math.round((100 * passed) / total)} %` : "–");
const days: [string, string][] = [
  ["Monday", "lundi"],
  ["Tuesday", "mardi"],
  ["Wednesday", "mercredi"],
  ["Thursday", "jeudi"],
  ["Friday", "vendredi"],
  ["Saturday", "samedi"],
  ["Sunday", "dimanche"],
];
const statusLabel: Record<ScenarioStatus, string> = { Draft: "à vérifier", Validated: "validé", Discarded: "écarté" };
const statusTone: Record<ScenarioStatus, string> = { Draft: "warn", Validated: "good", Discarded: "muted" };
const runLabel: Record<RunStatus, [string, string]> = {
  Running: ["en cours", "live"],
  Completed: ["terminée", "good"],
  Stopped: ["arrêtée", "warn"],
  Failed: ["échouée", "danger"],
};
const byLabel: Record<string, string> = { rules: "suggérée par les règles", admin: "fixée par l'admin", judge: "proposée par le juge" };

/** Calls the admin API; throws the server's message when it refuses. */
async function send<T>(token: string, method: "GET" | "POST" | "PUT" | "PATCH" | "DELETE", url: string, body?: unknown): Promise<T> {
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

/**
 * Freezes a decision as a scenario (admin signed in), then opens it in the administration.
 * Returns the error to show, or nothing when the page moves to the scenario.
 */
export async function createScenario(token: string, matchId: string, action: number, indicator?: string): Promise<string | undefined> {
  try {
    const scenario = await send<Scenario>(token, "POST", "/api/admin/scenarios", { matchId, action, indicator });
    sessionStorage.setItem("arena-admin-tab", "analysis");
    sessionStorage.setItem("arena-admin-analysis", "evals");
    sessionStorage.setItem(OpenScenarioKey, scenario.id);
    location.hash = "#/admin";
    return undefined;
  } catch (e) {
    return (e as Error).message;
  }
}

function Pill({ tone = "muted", children }: { tone?: string; children: React.ReactNode }) {
  return <span className={`adm-pill ${tone}`}>{children}</span>;
}

const list = (value: string) =>
  value
    .split(",")
    .map((v) => v.trim())
    .filter(Boolean);

export function AdminEvals({ token }: { token: string }) {
  const [open, setOpen] = useState<string | undefined>(() => sessionStorage.getItem(OpenScenarioKey) ?? undefined);
  useEffect(() => sessionStorage.removeItem(OpenScenarioKey), []);
  return (
    <>
      {open ? <ScenarioEditor token={token} id={open} onClose={() => setOpen(undefined)} /> : <ScenarioList token={token} onOpen={setOpen} />}
      <Runs token={token} />
      <EvalSettingsEditor token={token} />
    </>
  );
}

function ScenarioList({ token, onOpen }: { token: string; onOpen: (id: string) => void }) {
  const [filter, setFilter] = useState<ScenarioStatus | "">("");
  const [scenarios, setScenarios] = useState<Scenario[]>();
  const [error, setError] = useState<string>();
  useEffect(() => {
    send<Scenario[]>(token, "GET", `/api/admin/scenarios${filter ? `?status=${filter}` : ""}`)
      .then(setScenarios)
      .catch((e) => setError((e as Error).message));
  }, [token, filter]);

  return (
    <section className="adm-card wide">
      <header className="adm-card-head">
        <div>
          <h2>Scénarios</h2>
          <p className="muted">
            Des décisions réelles figées, reposées aux modèles et notées par le code. On en crée depuis « Façon de jouer » (classement) ou
            depuis un replay ouvert à une décision. Seuls les scénarios validés sont joués.
          </p>
        </div>
        <div className="adm-actions">
          {(["", "Draft", "Validated", "Discarded"] as const).map((s) => (
            <button key={s} className={`adm-btn small ${filter === s ? "primary" : "ghost"}`} onClick={() => setFilter(s)}>
              {s ? statusLabel[s] : "tous"}
            </button>
          ))}
        </div>
      </header>
      {error && <p className="adm-alert danger">{error}</p>}
      {scenarios && scenarios.length === 0 && <p className="adm-empty">Aucun scénario ici.</p>}
      {scenarios && scenarios.length > 0 && (
        <div className="adm-table-wrap">
          <table className="adm-table eval-table">
            <thead>
              <tr>
                <th>#</th>
                <th>Scénario</th>
                <th>État</th>
                <th>Réponse attendue</th>
                <th>Dernière exécution</th>
              </tr>
            </thead>
            <tbody>
              {scenarios.map((s) => (
                <tr key={s.id} className="eval-click" onClick={() => onOpen(s.id)}>
                  <td className="adm-num">{s.number}</td>
                  <td>
                    <b>{s.title}</b>
                    {s.sourceModel && (
                      <div className="muted small">
                        joué par <ModelChip model={s.sourceModel} />
                        {s.sourceIndicator && <> · {s.sourceIndicator}</>}
                      </div>
                    )}
                  </td>
                  <td>
                    <Pill tone={statusTone[s.status]}>{statusLabel[s.status]}</Pill>
                  </td>
                  <td className="small">{s.expectation ? describe(s.expectation, s) : <span className="muted">aucune</span>}</td>
                  <td>
                    {s.last.map((r) => (
                      <div key={r.model} className="small">
                        <ModelChip model={r.model} /> {r.passed}/{r.total}
                      </div>
                    ))}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
}

function describe(e: Expectation, s: Scenario) {
  const name = (seat: number) => s.seats.find((x) => x.seat === seat)?.name ?? `#${seat}`;
  const parts: string[] = [];
  if (e.actions?.length) parts.push(e.actions.join(" ou "));
  if (e.acceptedTargets?.length) parts.push(`cible : ${e.acceptedTargets.map(name).join(", ")}`);
  if (e.rejectedTargets?.length) parts.push(`jamais : ${e.rejectedTargets.map(name).join(", ")}`);
  if (e.text?.enabled) parts.push("règle de texte");
  return parts.join(" · ") || "vide";
}

type Mark = "" | "accepted" | "rejected";

function ScenarioEditor({ token, id, onClose }: { token: string; id: string; onClose: () => void }) {
  const [scenario, setScenario] = useState<Scenario>();
  const [marks, setMarks] = useState<Record<number, Mark>>({});
  const [actions, setActions] = useState<string[]>([]);
  const [textOn, setTextOn] = useState(false);
  const [mustAny, setMustAny] = useState("");
  const [mustNot, setMustNot] = useState("");
  const [title, setTitle] = useState("");
  const [notes, setNotes] = useState("");
  const [prompt, setPrompt] = useState<Prompt>();
  const [showPrompt, setShowPrompt] = useState(false);
  const [message, setMessage] = useState<{ text: string; tone: string }>();
  const [busy, setBusy] = useState(false);

  const load = useCallback(
    (s: Scenario) => {
      setScenario(s);
      const e = s.expectation ?? {};
      const m: Record<number, Mark> = {};
      (e.acceptedTargets ?? []).forEach((t) => (m[t] = "accepted"));
      (e.rejectedTargets ?? []).forEach((t) => (m[t] = "rejected"));
      setMarks(m);
      setActions(e.actions ?? []);
      setTextOn(e.text?.enabled ?? false);
      setMustAny((e.text?.mustContainAny ?? []).join(", "));
      setMustNot((e.text?.mustNotContain ?? []).join(", "));
      setTitle(s.title);
      setNotes(s.notes ?? "");
    },
    [],
  );

  useEffect(() => {
    send<Scenario>(token, "GET", `/api/admin/scenarios/${id}`)
      .then(load)
      .catch((e) => setMessage({ text: (e as Error).message, tone: "danger" }));
  }, [token, id, load]);

  useEffect(() => {
    if (!showPrompt || prompt) return;
    send<Prompt>(token, "GET", `/api/admin/scenarios/${id}/prompt`).then(setPrompt).catch(() => undefined);
  }, [showPrompt, prompt, token, id]);

  if (!scenario) return <section className="adm-card wide">{message ? <p className="adm-alert danger">{message.text}</p> : <p className="adm-empty">Chargement…</p>}</section>;

  const expectation: Expectation = {
    actions: actions.length ? actions : null,
    acceptedTargets: Object.entries(marks).filter(([, m]) => m === "accepted").map(([t]) => Number(t)),
    rejectedTargets: Object.entries(marks).filter(([, m]) => m === "rejected").map(([t]) => Number(t)),
    text: { enabled: textOn, mustContainAny: list(mustAny), mustNotContain: list(mustNot) },
  };
  const targets = [...new Set(scenario.options.flatMap((o) => o.targets))].sort((a, b) => a - b);
  const name = (seat: number) => scenario.seats.find((x) => x.seat === seat)?.name ?? `#${seat}`;

  const save = async (status?: ScenarioStatus) => {
    setBusy(true);
    try {
      const saved = await send<Scenario>(token, "PATCH", `/api/admin/scenarios/${id}`, { title, notes, expectation, status });
      load(saved);
      setMessage({ text: status ? `Scénario ${statusLabel[status]}.` : "Enregistré.", tone: "" });
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    } finally {
      setBusy(false);
    }
  };
  const remove = async () => {
    if (!confirm(`Supprimer le scénario #${scenario.number} et ses résultats ?`)) return;
    try {
      await send(token, "DELETE", `/api/admin/scenarios/${id}`);
      onClose();
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };
  const cycle = (seat: number) =>
    setMarks({ ...marks, [seat]: marks[seat] === "accepted" ? "rejected" : marks[seat] === "rejected" ? "" : "accepted" });

  return (
    <section className="adm-card wide">
      <header className="adm-card-head">
        <div>
          <h2>
            Scénario #{scenario.number} <Pill tone={statusTone[scenario.status]}>{statusLabel[scenario.status]}</Pill>
          </h2>
          <p className="muted">
            {scenario.playerName} ({scenario.role ?? "?"}) · décision « {scenario.decision} » · tour {scenario.round} · {scenario.language} · mémoire{" "}
            {scenario.memory}
            {scenario.sourceMatchId && (
              <>
                {" · "}
                <a href={`#/replay/${scenario.sourceMatchId}?action=${scenario.sourceAction}`}>partie #{scenario.sourceMatchNumber}, décision {scenario.sourceAction}</a>
              </>
            )}
          </p>
        </div>
        <div className="adm-actions">
          <button className="adm-btn ghost" onClick={onClose}>
            ← Liste
          </button>
        </div>
      </header>

      <div className="eval-grid">
        <div>
          <h3>Ce que sait le joueur</h3>
          <dl className="eval-state">
            {Object.entries(scenario.privateState).map(([k, v]) => (
              <div key={k}>
                <dt>{k}</dt>
                <dd>{v}</dd>
              </div>
            ))}
          </dl>
          {scenario.played && (
            <p className="small">
              Joué dans la partie{scenario.sourceModel && <> par <ModelChip model={scenario.sourceModel} /></>} : <b>{scenario.played.kind}</b>
              {scenario.played.target != null && <> → {name(scenario.played.target)}</>}
              {scenario.played.text && <> « {scenario.played.text} »</>}
            </p>
          )}
          {scenario.notes && <p className="small muted">{scenario.notes}</p>}
        </div>

        <div>
          <h3>Réponse attendue</h3>
          <p className="muted small">
            {scenario.expectedBy ? byLabel[scenario.expectedBy] ?? scenario.expectedBy : "pas encore fixée"}. Cliquez sur un joueur : attendu ✓, refusé ✕,
            indifférent.
          </p>
          <div className="eval-choices">
            {scenario.options.map((o) => (
              <label key={o.kind} className="eval-chip">
                <input
                  type="checkbox"
                  checked={actions.includes(o.kind)}
                  onChange={(e) => setActions(e.target.checked ? [...actions, o.kind] : actions.filter((a) => a !== o.kind))}
                />
                {o.kind}
              </label>
            ))}
            <span className="muted small">{actions.length ? "seuls ces choix passent" : "tout choix passe"}</span>
          </div>
          {targets.length > 0 && (
            <div className="eval-choices">
              {targets.map((t) => (
                <button key={t} className={`eval-target ${marks[t] ?? ""}`} onClick={() => cycle(t)} title={`place ${t}`}>
                  {marks[t] === "accepted" ? "✓ " : marks[t] === "rejected" ? "✕ " : ""}
                  {name(t)}
                </button>
              ))}
            </div>
          )}
          <div className="eval-text">
            <label className="adm-switch-line">
              <label className="adm-switch">
                <input type="checkbox" checked={textOn} onChange={(e) => setTextOn(e.target.checked)} />
                <span />
              </label>
              Règle sur le texte <span className="muted small">(désactivée par défaut : les mots trahissent mal l'intention)</span>
            </label>
            {textOn && (
              <div className="adm-fields">
                <label className="adm-field">
                  <span>Doit contenir l'un de</span>
                  <input value={mustAny} onChange={(e) => setMustAny(e.target.value)} placeholder="loup, suspect" />
                </label>
                <label className="adm-field">
                  <span>Ne doit pas contenir</span>
                  <input value={mustNot} onChange={(e) => setMustNot(e.target.value)} placeholder="je suis loup" />
                </label>
              </div>
            )}
          </div>
          <div className="adm-fields">
            <label className="adm-field">
              <span>Titre</span>
              <input value={title} onChange={(e) => setTitle(e.target.value)} />
            </label>
            <label className="adm-field">
              <span>Notes</span>
              <input value={notes} onChange={(e) => setNotes(e.target.value)} placeholder="pourquoi cette réponse" />
            </label>
          </div>
        </div>
      </div>

      {message && <p className={`adm-alert ${message.tone}`}>{message.text}</p>}
      <div className="adm-actions">
        <button className="adm-btn ghost" onClick={remove} disabled={busy}>
          Supprimer
        </button>
        <button className="adm-btn ghost" onClick={() => setShowPrompt(!showPrompt)}>
          {showPrompt ? "Masquer le prompt" : "Voir le prompt exact"}
        </button>
        {scenario.status !== "Discarded" && (
          <button className="adm-btn ghost" onClick={() => save("Discarded")} disabled={busy}>
            Écarter
          </button>
        )}
        <button className="adm-btn" onClick={() => save()} disabled={busy}>
          Enregistrer
        </button>
        <button className="adm-btn primary" onClick={() => save("Validated")} disabled={busy}>
          {scenario.status === "Validated" ? "Enregistrer (validé)" : "Valider"}
        </button>
      </div>

      {showPrompt && (
        <div className="eval-prompt">
          {!prompt && <p className="adm-empty">Chargement…</p>}
          {prompt && (
            <>
              <h4>Système</h4>
              <pre>{prompt.system}</pre>
              <h4>Historique ({prompt.history.length})</h4>
              <pre>{prompt.history.join("\n")}</pre>
              <h4>Consigne</h4>
              <pre>{prompt.instruction}</pre>
            </>
          )}
        </div>
      )}
    </section>
  );
}

function Runs({ token }: { token: string }) {
  const [runs, setRuns] = useState<Run[]>();
  const [models, setModels] = useState("");
  const [trials, setTrials] = useState("");
  const [cap, setCap] = useState("");
  const [message, setMessage] = useState<{ text: string; tone: string }>();
  const [open, setOpen] = useState<string>();

  const refresh = useCallback(() => {
    send<Run[]>(token, "GET", "/api/admin/evals").then(setRuns).catch(() => undefined);
  }, [token]);
  const running = runs?.some((r) => r.status === "Running");
  useEffect(() => {
    refresh();
    const timer = setInterval(refresh, running ? 3000 : 30000);
    return () => clearInterval(timer);
  }, [refresh, running]);

  const start = async () => {
    try {
      const run = await send<Run>(token, "POST", "/api/admin/evals", {
        models: list(models),
        trials: trials ? Number(trials) : null,
        maxCostUsd: cap ? Number(cap) : null,
      });
      setMessage({ text: `Exécution #${run.number} lancée : ${run.trialsPlanned} essais prévus.`, tone: "" });
      setOpen(run.id);
      refresh();
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };
  const stop = async (run: Run) => {
    try {
      await send(token, "POST", `/api/admin/evals/${run.id}/stop`);
      refresh();
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };

  return (
    <section className="adm-card wide">
      <header className="adm-card-head">
        <div>
          <h2>Exécutions</h2>
          <p className="muted">
            Chaque scénario validé est posé k fois à chaque modèle, avec une personnalité neutre. Le coût compte dans le budget ; l'exécution s'arrête
            à son plafond. Champs vides : les réglages ci-dessous.
          </p>
        </div>
      </header>
      <div className="adm-fields">
        <label className="adm-field">
          <span>Modèles (séparés par des virgules)</span>
          <input value={models} onChange={(e) => setModels(e.target.value)} placeholder="réglages, sinon les modèles actifs" />
        </label>
        <label className="adm-field">
          <span>Essais par scénario</span>
          <input type="number" min={1} max={20} value={trials} onChange={(e) => setTrials(e.target.value)} placeholder="réglages" />
        </label>
        <label className="adm-field">
          <span>Plafond ($)</span>
          <input type="number" min={0} step={0.1} value={cap} onChange={(e) => setCap(e.target.value)} placeholder="réglages" />
        </label>
      </div>
      {message && <p className={`adm-alert ${message.tone}`}>{message.text}</p>}
      <div className="adm-actions">
        <button className="adm-btn primary" onClick={start} disabled={running}>
          Lancer
        </button>
      </div>

      {runs && runs.length === 0 && <p className="adm-empty">Aucune exécution.</p>}
      {runs && runs.length > 0 && (
        <div className="adm-table-wrap">
          <table className="adm-table eval-table">
            <thead>
              <tr>
                <th>#</th>
                <th>État</th>
                <th>Essais</th>
                <th>Coût</th>
                <th>Réussite par modèle</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {runs.map((r) => (
                <tr key={r.id} className={`eval-click${open === r.id ? " on" : ""}`} onClick={() => setOpen(open === r.id ? undefined : r.id)}>
                  <td className="adm-num">{r.number}</td>
                  <td>
                    <Pill tone={runLabel[r.status][1]}>{runLabel[r.status][0]}</Pill>
                    <div className="muted small">
                      {r.trigger === "weekly" ? "hebdo" : "manuelle"} · {new Date(r.startedAt).toLocaleString("fr-FR")}
                    </div>
                    {r.error && <div className="muted small">{r.error}</div>}
                  </td>
                  <td>
                    {r.trialsDone}/{r.trialsPlanned}
                    <div className="muted small">
                      {r.scenarios} scénarios × k={r.trials}
                    </div>
                  </td>
                  <td>
                    {usd(r.costUsd)} <span className="muted small">/ {usd(r.maxCostUsd)}</span>
                  </td>
                  <td>
                    {r.results.map((m) => (
                      <div key={m.model} className="small">
                        <ModelChip model={m.model} /> <b>{percent(m.passed, m.total)}</b>{" "}
                        <span className="muted" title="scénarios réussis à chaque essai / au moins une fois">
                          ({m.allPassed}/{m.scenarios} toujours, {m.anyPassed}/{m.scenarios} au moins une fois)
                        </span>
                      </div>
                    ))}
                  </td>
                  <td>
                    {r.status === "Running" && (
                      <button
                        className="adm-btn small ghost"
                        onClick={(e) => {
                          e.stopPropagation();
                          stop(r);
                        }}
                      >
                        Arrêter
                      </button>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {open && <RunDetail token={token} id={open} key={`${open}-${runs?.find((r) => r.id === open)?.trialsDone}`} />}
    </section>
  );
}

function RunDetail({ token, id }: { token: string; id: string }) {
  const [detail, setDetail] = useState<{ run: Run; cells: Cell[] }>();
  const [pick, setPick] = useState<{ scenario: string; model: string }>();
  const [trials, setTrials] = useState<Trial[]>();
  useEffect(() => {
    send<{ run: Run; cells: Cell[] }>(token, "GET", `/api/admin/evals/${id}`).then(setDetail).catch(() => undefined);
  }, [token, id]);
  useEffect(() => {
    if (!pick) return setTrials(undefined);
    send<Trial[]>(token, "GET", `/api/admin/evals/${id}/trials?scenario=${pick.scenario}&model=${encodeURIComponent(pick.model)}`)
      .then(setTrials)
      .catch(() => undefined);
  }, [token, id, pick]);
  if (!detail) return null;
  const models = detail.run.models;
  const scenarios = [...new Map(detail.cells.map((c) => [c.scenarioId, c])).values()];
  return (
    <div className="eval-detail">
      <h3>Exécution #{detail.run.number} : scénario par modèle</h3>
      <div className="adm-table-wrap">
        <table className="adm-table eval-table">
          <thead>
            <tr>
              <th>Scénario</th>
              {models.map((m) => (
                <th key={m}>
                  <ModelChip model={m} />
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {scenarios.map((s) => (
              <tr key={s.scenarioId}>
                <td>
                  #{s.number} {s.title}
                </td>
                {models.map((m) => {
                  const cell = detail.cells.find((c) => c.scenarioId === s.scenarioId && c.model === m);
                  const on = pick?.scenario === s.scenarioId && pick.model === m;
                  return (
                    <td key={m}>
                      {cell && (
                        <button
                          className={`eval-cell ${cell.passed === cell.total ? "good" : cell.passed === 0 ? "bad" : "mixed"}${on ? " on" : ""}`}
                          onClick={() => setPick(on ? undefined : { scenario: s.scenarioId, model: m })}
                        >
                          {cell.passed}/{cell.total}
                        </button>
                      )}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {trials && (
        <ol className="eval-trials">
          {trials.map((t) => (
            <li key={t.index} className={t.passed ? "good" : "bad"}>
              <b>
                {t.passed ? "✓" : "✕"} essai {t.trial}
              </b>{" "}
              {t.action ? (
                <>
                  {t.action.kind}
                  {t.targetName && <> → {t.targetName}</>}
                  {t.action.text && <> « {t.action.text} »</>}
                </>
              ) : (
                <span className="muted">pas de réponse valide</span>
              )}{" "}
              <span className="muted small">
                · {t.reason} · {t.attempts} tentative{t.attempts > 1 ? "s" : ""} · {usd(t.costUsd)} · {(t.durationMs / 1000).toFixed(1)} s
              </span>
              {t.thought && <p className="eval-thought">{t.thought}</p>}
              {t.errors.length > 0 && <p className="muted small">Erreurs : {t.errors.join(" | ")}</p>}
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}

function EvalSettingsEditor({ token }: { token: string }) {
  const [draft, setDraft] = useState<Settings & { modelsText: string }>();
  const [message, setMessage] = useState<{ text: string; tone: string }>();
  useEffect(() => {
    send<Settings>(token, "GET", "/api/admin/evals/settings")
      .then((s) => setDraft({ ...s, modelsText: s.models.join(", ") }))
      .catch((e) => setMessage({ text: (e as Error).message, tone: "danger" }));
  }, [token]);
  if (!draft) return null;
  const save = async () => {
    try {
      const { modelsText, ...rest } = draft;
      const saved = await send<Settings>(token, "PUT", "/api/admin/evals/settings", { ...rest, models: list(modelsText) });
      setDraft({ ...saved, modelsText: saved.models.join(", ") });
      setMessage({ text: "Réglages enregistrés.", tone: "" });
    } catch (e) {
      setMessage({ text: (e as Error).message, tone: "danger" });
    }
  };
  return (
    <section className="adm-card">
      <header className="adm-card-head">
        <div>
          <h2>Réglages des évaluations</h2>
          <p className="muted">Valeurs par défaut des exécutions, et passage hebdomadaire automatique (rattrapé dans les 24 h si l'arène était arrêtée).</p>
        </div>
      </header>
      <label className="adm-switch-line">
        <label className="adm-switch">
          <input type="checkbox" checked={draft.weekly} onChange={(e) => setDraft({ ...draft, weekly: e.target.checked })} />
          <span />
        </label>
        Chaque semaine
      </label>
      <div className="adm-fields">
        <label className="adm-field">
          <span>Jour</span>
          <select value={draft.day} onChange={(e) => setDraft({ ...draft, day: e.target.value })}>
            {days.map(([v, l]) => (
              <option key={v} value={v}>
                {l}
              </option>
            ))}
          </select>
        </label>
        <label className="adm-field">
          <span>Heure (UTC)</span>
          <input type="number" min={0} max={23} value={draft.hourUtc} onChange={(e) => setDraft({ ...draft, hourUtc: Number(e.target.value) })} />
        </label>
        <label className="adm-field">
          <span>Modèles</span>
          <input value={draft.modelsText} onChange={(e) => setDraft({ ...draft, modelsText: e.target.value })} placeholder="vide : les modèles actifs" />
        </label>
        <label className="adm-field">
          <span>Essais par scénario (k)</span>
          <input type="number" min={1} max={20} value={draft.trials} onChange={(e) => setDraft({ ...draft, trials: Number(e.target.value) })} />
        </label>
        <label className="adm-field">
          <span>Plafond par exécution ($)</span>
          <input type="number" min={0} step={0.1} value={draft.maxCostUsd} onChange={(e) => setDraft({ ...draft, maxCostUsd: Number(e.target.value) })} />
        </label>
      </div>
      {message && <p className={`adm-alert ${message.tone}`}>{message.text}</p>}
      <div className="adm-actions">
        <button className="adm-btn primary" onClick={save}>
          Enregistrer
        </button>
      </div>
    </section>
  );
}

/**
 * « Créer un scénario » next to a decision, for an administrator signed in in this tab
 * (the token is the one the administration keeps in sessionStorage); nothing otherwise.
 */
export function NewScenarioButton({ matchId, action, indicator }: { matchId: string; action: number; indicator?: string }) {
  const token = sessionStorage.getItem("arena-admin-token");
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  if (!token) return null;
  return (
    <>
      <button
        className="scenario-btn"
        disabled={busy}
        title="Figer cette décision comme scénario d'évaluation (administration)"
        onClick={async () => {
          setBusy(true);
          setError(await createScenario(token, matchId, action, indicator));
          setBusy(false);
        }}
      >
        + scénario
      </button>
      {error && <span className="warn small"> {error}</span>}
    </>
  );
}
