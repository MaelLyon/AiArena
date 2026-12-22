import { useEffect, useMemo, useRef, useState } from "react";
import { forceCollide, forceLink, forceManyBody, forceSimulation, forceX, forceY, type SimulationNodeDatum } from "d3-force";
import "./map.css";

// The explorable map of the arena. The graph is generated from the code by the tests
// (tests/AiArena.Orchestration.Tests/ArchitectureMap.cs), the descriptions come from
// docs/architecture.md: both stay true as the code changes.

type Kind = "page" | "route" | "service" | "setting" | "table" | "game" | "external";
interface MapNode {
  id: string;
  label: string;
  kind: Kind;
  domain: string;
  description: string;
  files: string[];
}
interface MapEdge {
  from: string;
  to: string;
  kind: "uses" | "stores" | "serves" | "calls" | "plays";
}
interface ArenaMap {
  nodes: MapNode[];
  edges: MapEdge[];
}
interface Placed extends MapNode, SimulationNodeDatum {
  x: number;
  y: number;
}

/** Features, in a fixed order: the colour follows the feature (validated dark palette, socle in neutral grey). */
const domains: { id: string; label: string; color: string }[] = [
  { id: "parties", label: "Parties", color: "#338ced" },
  { id: "diffusion", label: "Diffusion", color: "#e76624" },
  { id: "evaluations", label: "Évaluations", color: "#00a888" },
  { id: "rapports", label: "Rapports", color: "#d28e05" },
  { id: "paris", label: "Twitch", color: "#e24d8b" },
  { id: "ia", label: "IA", color: "#0aac23" },
  { id: "jeux", label: "Jeux", color: "#9887ef" },
  { id: "socle", label: "Socle", color: "#8f93ab" },
];
const domainOf = (id: string) => domains.find((d) => d.id === id) ?? domains[domains.length - 1];

const kinds: Record<Kind, { label: string; plural: string; layer: number }> = {
  page: { label: "Page du site", plural: "Écrans", layer: 0 },
  route: { label: "Route d'API", plural: "API", layer: 1 },
  service: { label: "Service", plural: "Services", layer: 2 },
  setting: { label: "Réglage", plural: "Réglages", layer: 4 },
  table: { label: "Table", plural: "Données", layer: 4 },
  game: { label: "Jeu", plural: "Jeux", layer: 4 },
  external: { label: "Extérieur", plural: "Extérieur", layer: 4 },
};
const layers = ["Écrans", "API", "Services appelés par l'API", "Services internes", "Données, réglages, extérieur"];
const layerX = [0, 250, 510, 790, 1070];

/** How an edge reads, from its start and from its end. */
const verbs: Record<MapEdge["kind"], [string, string]> = {
  uses: ["utilise", "utilisé par"],
  stores: ["lit et écrit", "lue et écrite par"],
  serves: ["appelle", "appelé par"],
  calls: ["appelle", "appelé par"],
  plays: ["joue à", "joué par"],
};

const repository = "https://github.com/MaelLyon/AiArena/blob/main/";

async function load(token: string): Promise<ArenaMap> {
  const response = await fetch("/api/admin/map", { headers: { "X-Admin-Token": token } });
  if (response.status === 401) throw new Error("Jeton refusé.");
  if (response.status === 404) throw new Error("Carte absente du serveur : lancer les tests pour la générer.");
  if (!response.ok) throw new Error(`${response.status} ${response.statusText}`);
  return response.json();
}

/** Places the blocks: in columns (screens → API → services → data), or freely by their links. */
function layout(map: ArenaMap, nodes: MapNode[], mode: "layers" | "free"): Map<string, Placed> {
  // Services an API route calls are the entry points; the others work behind them.
  const called = new Set(map.edges.filter((e) => e.from.startsWith("route:")).map((e) => e.to));
  const column = (n: MapNode) => (n.kind === "service" && !called.has(n.id) ? 3 : kinds[n.kind].layer);
  const placed: Placed[] = nodes.map((n, i) => ({ ...n, x: layerX[column(n)] + (i % 3) * 10, y: (i * 37) % 700 }));
  const byId = new Map(placed.map((n) => [n.id, n]));
  const links = map.edges.filter((e) => byId.has(e.from) && byId.has(e.to)).map((e) => ({ source: e.from, target: e.to }));
  const domainY = (n: MapNode) => domains.findIndex((d) => d.id === n.domain) * 110;
  const free = mode === "free";
  const simulation = forceSimulation<Placed>(placed)
    .force("link", forceLink<Placed, { source: string; target: string }>(links).id((n) => n.id).distance(free ? 95 : 120).strength(free ? 0.25 : 0.05))
    .force("charge", forceManyBody().strength(free ? -700 : -60))
    .force("collide", forceCollide<Placed>().radius(free ? 30 : 17).iterations(3))
    .force("x", free ? forceX<Placed>(0).strength(0.07) : forceX<Placed>((n) => layerX[column(n)]).strength(1))
    .force("y", free ? forceY<Placed>(0).strength(0.07) : forceY<Placed>(domainY).strength(0.25))
    .stop();
  for (let i = 0; i < 400; i++) simulation.tick();
  if (mode === "layers") {
    // Each column is a list: the order the simulation found, one label per line.
    for (let c = 0; c < layers.length; c++) {
      const list = placed.filter((n) => column(n) === c).sort((a, b) => a.y - b.y);
      list.forEach((n, i) => {
        n.x = layerX[c];
        if (i > 0) n.y = Math.max(n.y, list[i - 1].y + 26);
      });
    }
  }
  return byId;
}

function Shape({ node, r, color }: { node: MapNode; r: number; color: string }) {
  switch (node.kind) {
    case "page":
      return <rect x={-r * 1.3} y={-r * 0.8} width={r * 2.6} height={r * 1.6} rx={4} fill={color} />;
    case "route":
      return <rect x={-r * 0.8} y={-r * 0.8} width={r * 1.6} height={r * 1.6} transform="rotate(45)" rx={2} fill={color} />;
    case "table":
      return <rect x={-r * 0.9} y={-r * 0.9} width={r * 1.8} height={r * 1.8} rx={3} fill={color} />;
    case "setting":
      return <circle r={r * 0.6} fill="none" stroke={color} strokeWidth={2.5} />;
    case "game":
      return <polygon points={`0,${-r * 1.1} ${r},${r * 0.8} ${-r},${r * 0.8}`} fill={color} />;
    case "external":
      return (
        <>
          <circle r={r * 1.15} fill="none" stroke={color} strokeWidth={2} />
          <circle r={r * 0.6} fill={color} />
        </>
      );
    default:
      return <circle r={r} fill={color} />;
  }
}

export function AdminMap({ token }: { token: string }) {
  const [map, setMap] = useState<ArenaMap>();
  const [error, setError] = useState<string>();
  const [mode, setMode] = useState<"layers" | "free">("layers");
  // On a phone the graph is unreadable and takes the scroll gesture: the list comes first.
  const [view, setView] = useState<"graph" | "list">(() => (matchMedia("(max-width: 760px)").matches ? "list" : "graph"));
  const [showSettings, setShowSettings] = useState(false);
  const [selected, setSelected] = useState<string>();
  const [focusDomain, setFocusDomain] = useState<string>();
  const [hover, setHover] = useState<{ node: MapNode; x: number; y: number }>();
  const [search, setSearch] = useState("");
  const [moved, setMoved] = useState<Record<string, { x: number; y: number }>>({});
  const [zoom, setZoom] = useState<{ x: number; y: number; k: number }>({ x: 0, y: 0, k: 1 });
  const svg = useRef<SVGSVGElement>(null);
  const drag = useRef<{ id?: string; startX: number; startY: number; origin: { x: number; y: number }; moved: boolean } | undefined>(undefined);

  useEffect(() => {
    load(token).then(setMap, (e: Error) => setError(e.message));
  }, [token]);

  const nodes = useMemo(() => map?.nodes.filter((n) => showSettings || n.kind !== "setting") ?? [], [map, showSettings]);
  const placed = useMemo(() => (map ? layout(map, nodes, mode) : new Map<string, Placed>()), [map, nodes, mode]);
  const edges = useMemo(() => map?.edges.filter((e) => placed.has(e.from) && placed.has(e.to)) ?? [], [map, placed]);
  useEffect(() => {
    setMoved({});
    setZoom({ x: 0, y: 0, k: 1 });
  }, [mode, showSettings]);

  const position = (id: string) => moved[id] ?? placed.get(id)!;

  // The area the blocks take, for the view box (labels run to the right of each block).
  const bounds = useMemo(() => {
    const all = [...placed.values()];
    if (all.length === 0) return { x: 0, y: 0, w: 100, h: 100 };
    const xs = all.map((n) => n.x);
    const ys = all.map((n) => n.y);
    const x = Math.min(...xs) - 60;
    const y = Math.min(...ys) - (mode === "layers" ? 70 : 40);
    return { x, y, w: Math.max(...xs) + 230 - x, h: Math.max(...ys) + 40 - y };
  }, [placed, mode]);

  // What is lit: the selected block and its neighbours, or a feature and its neighbours, or the search.
  const query = search.trim().toLowerCase();
  const lit = useMemo(() => {
    if (selected) {
      const ids = new Set([selected]);
      edges.forEach((e) => {
        if (e.from === selected) ids.add(e.to);
        if (e.to === selected) ids.add(e.from);
      });
      return ids;
    }
    if (focusDomain) {
      const own = new Set(nodes.filter((n) => n.domain === focusDomain).map((n) => n.id));
      const ids = new Set(own);
      edges.forEach((e) => {
        if (own.has(e.from)) ids.add(e.to);
        if (own.has(e.to)) ids.add(e.from);
      });
      return ids;
    }
    if (query) return new Set(nodes.filter((n) => n.label.toLowerCase().includes(query) || n.description.toLowerCase().includes(query)).map((n) => n.id));
    return undefined;
  }, [selected, focusDomain, query, nodes, edges]);
  const edgeLit = (e: MapEdge) =>
    selected ? e.from === selected || e.to === selected : focusDomain ? lit!.has(e.from) && lit!.has(e.to) && (placed.get(e.from)!.domain === focusDomain || placed.get(e.to)!.domain === focusDomain) : !!lit && lit.has(e.from) && lit.has(e.to);

  const choose = (id?: string) => {
    setSelected(id);
    setFocusDomain(undefined);
  };
  const panel = useRef<HTMLElement>(null);
  useEffect(() => {
    if (selected) panel.current?.scrollIntoView({ block: "nearest", behavior: "smooth" });
  }, [selected]);

  // Pointer: a block is dragged, the background pans; a click without moving selects.
  const toWorld = (clientX: number, clientY: number) => {
    const rect = svg.current!.getBoundingClientRect();
    const scale = bounds.w / zoom.k / rect.width;
    return { dx: clientX * scale, dy: clientY * scale, scale };
  };
  const onPointerDown = (event: React.PointerEvent, id?: string) => {
    event.stopPropagation();
    (event.target as Element).setPointerCapture?.(event.pointerId);
    drag.current = { id, startX: event.clientX, startY: event.clientY, origin: id ? { ...position(id) } : { x: zoom.x, y: zoom.y }, moved: false };
  };
  const onPointerMove = (event: React.PointerEvent) => {
    const d = drag.current;
    if (!d) return;
    const { scale } = toWorld(0, 0);
    const dx = (event.clientX - d.startX) * scale;
    const dy = (event.clientY - d.startY) * scale;
    if (Math.abs(dx) + Math.abs(dy) > 2) d.moved = true;
    if (d.id) setMoved((m) => ({ ...m, [d.id!]: { x: d.origin.x + dx, y: d.origin.y + dy } }));
    else setZoom((z) => ({ ...z, x: d.origin.x - dx, y: d.origin.y - dy }));
  };
  const onPointerUp = () => {
    const d = drag.current;
    drag.current = undefined;
    if (d && !d.moved) choose(d.id && d.id !== selected ? d.id : undefined);
  };
  const onWheel = (event: React.WheelEvent) => {
    const k = Math.min(4, Math.max(0.5, zoom.k * (event.deltaY < 0 ? 1.15 : 1 / 1.15)));
    setZoom((z) => ({ ...z, k }));
  };

  if (error) return <p className="adm-alert danger">{error}</p>;
  if (!map) return <p className="adm-empty">Chargement de la carte…</p>;

  const view_w = bounds.w / zoom.k;
  const view_h = bounds.h / zoom.k;
  const viewBox = `${bounds.x + (bounds.w - view_w) / 2 + zoom.x} ${bounds.y + (bounds.h - view_h) / 2 + zoom.y} ${view_w} ${view_h}`;
  const current = selected ? map.nodes.find((n) => n.id === selected) : undefined;
  const byId = new Map(map.nodes.map((n) => [n.id, n]));
  const counts = domains.map((d) => ({ ...d, count: nodes.filter((n) => n.domain === d.id).length }));
  const linkCount = (id: string) => edges.filter((e) => e.from === id || e.to === id).length;

  return (
    <section className="adm-card wide map">
      <header className="adm-card-head">
        <div>
          <h2>Carte de l'arène</h2>
          <p className="muted">
            {nodes.length} blocs, {edges.length} liens, lus dans le code. Cliquer un bloc pour voir ce qu'il fait et à quoi il est relié ; glisser pour déplacer, molette pour zoomer.
          </p>
        </div>
        <div className="map-toggles" role="group" aria-label="Affichage">
          <button className={`adm-btn small ${view === "graph" ? "primary" : ""}`} onClick={() => setView("graph")}>Graphe</button>
          <button className={`adm-btn small ${view === "list" ? "primary" : ""}`} onClick={() => setView("list")}>Liste</button>
        </div>
      </header>

      <div className="map-controls">
        <input
          className="adm-search"
          type="search"
          placeholder="Chercher un bloc (rapport, budget, Twitch…)"
          value={search}
          onChange={(e) => {
            setSearch(e.target.value);
            choose(undefined);
          }}
          onKeyDown={(e) => {
            const first = nodes.find((n) => n.label.toLowerCase().includes(query) || n.description.toLowerCase().includes(query));
            if (e.key === "Enter" && query && first) choose(first.id);
          }}
        />
        {view === "graph" && (
          <div className="map-toggles" role="group" aria-label="Disposition">
            <button className={`adm-btn small ${mode === "layers" ? "primary" : ""}`} onClick={() => setMode("layers")} title="Des écrans aux données, de gauche à droite">Couches</button>
            <button className={`adm-btn small ${mode === "free" ? "primary" : ""}`} onClick={() => setMode("free")} title="Les blocs liés se rapprochent">Libre</button>
          </div>
        )}
        <label className="adm-inline">
          <input type="checkbox" checked={showSettings} onChange={(e) => setShowSettings(e.target.checked)} /> Réglages
        </label>
      </div>

      <div className="map-legend">
        {counts.map((d) => (
          <button
            key={d.id}
            className={`map-chip ${focusDomain === d.id ? "on" : ""} ${focusDomain && focusDomain !== d.id ? "off" : ""}`}
            onClick={() => {
              setSelected(undefined);
              setFocusDomain(focusDomain === d.id ? undefined : d.id);
            }}
            title={`Montrer ${d.label} et ce qui y est relié`}
          >
            <i style={{ background: d.color }} /> {d.label} <span className="muted">{d.count}</span>
          </button>
        ))}
        <span className="map-shapes muted">
          {(["page", "route", "service", "table", "external"] as Kind[]).map((k) => (
            <span key={k}>
              <svg width="18" height="18" viewBox="-9 -9 18 18" aria-hidden>
                <Shape node={{ kind: k } as MapNode} r={6} color="#8f93ab" />
              </svg>
              {kinds[k].label}
            </span>
          ))}
        </span>
      </div>

      {view === "list" ? (
        <div className="adm-table-wrap">
          <table className="adm-table map-list">
            <thead>
              <tr>
                <th>Bloc</th>
                <th>Type</th>
                <th>Fonctionnalité</th>
                <th>Rôle</th>
                <th>Liens</th>
              </tr>
            </thead>
            <tbody>
              {nodes
                .filter((n) => !lit || lit.has(n.id))
                .sort((a, b) => domains.findIndex((d) => d.id === a.domain) - domains.findIndex((d) => d.id === b.domain) || kinds[a.kind].layer - kinds[b.kind].layer || a.label.localeCompare(b.label))
                .map((n) => (
                  <tr key={n.id} className={n.id === selected ? "on" : ""} onClick={() => choose(n.id)}>
                    <td><b>{n.label}</b></td>
                    <td className="muted">{kinds[n.kind].label}</td>
                    <td><i className="map-dot" style={{ background: domainOf(n.domain).color }} /> {domainOf(n.domain).label}</td>
                    <td>{n.description}</td>
                    <td className="num">{linkCount(n.id)}</td>
                  </tr>
                ))}
            </tbody>
          </table>
        </div>
      ) : (
        <div className="map-stage">
          <svg
            ref={svg}
            className="map-svg"
            viewBox={viewBox}
            onPointerDown={(e) => onPointerDown(e)}
            onPointerMove={onPointerMove}
            onPointerUp={onPointerUp}
            onWheel={onWheel}
            role="img"
            aria-label="Graphe des blocs de l'arène et de leurs liens"
          >
            <defs>
              <marker id="map-arrow" viewBox="0 0 10 10" refX="10" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M0,1 L10,5 L0,9 z" fill="#8f93ab" />
              </marker>
              <marker id="map-arrow-lit" viewBox="0 0 10 10" refX="10" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M0,1 L10,5 L0,9 z" fill="#ece9f2" />
              </marker>
            </defs>
            {mode === "layers" &&
              layers.map((l, i) => (
                <text key={l} className="map-layer" x={layerX[i] - 12} y={bounds.y + 24}>
                  {l}
                </text>
              ))}
            <g>
              {edges.map((e) => {
                const a = position(e.from);
                const b = position(e.to);
                const on = edgeLit(e);
                const dx = b.x - a.x;
                const dy = b.y - a.y;
                const len = Math.hypot(dx, dy) || 1;
                const end = { x: b.x - (dx / len) * 13, y: b.y - (dy / len) * 13 };
                const bend = mode === "layers" ? Math.abs(dx) * 0.45 : 0;
                return (
                  <path
                    key={`${e.from}>${e.to}`}
                    className={`map-edge ${on ? "on" : lit ? "dim" : ""}`}
                    d={`M${a.x},${a.y} C${a.x + bend},${a.y} ${end.x - bend * Math.sign(dx)},${end.y} ${end.x},${end.y}`}
                    markerEnd={`url(#${on ? "map-arrow-lit" : "map-arrow"})`}
                  />
                );
              })}
            </g>
            <g>
              {nodes.map((n) => {
                const p = position(n.id);
                const color = domainOf(n.domain).color;
                const dim = lit && !lit.has(n.id);
                return (
                  <g
                    key={n.id}
                    className={`map-node ${dim ? "dim" : ""} ${n.id === selected ? "on" : ""}`}
                    transform={`translate(${p.x},${p.y})`}
                    onPointerDown={(e) => onPointerDown(e, n.id)}
                    onPointerEnter={(e) => setHover({ node: n, x: e.clientX, y: e.clientY })}
                    onPointerLeave={() => setHover(undefined)}
                  >
                    <circle r={16} className="map-hit" />
                    {n.id === selected && <circle r={14} className="map-ring" />}
                    <Shape node={n} r={n.kind === "service" ? 8 : 7} color={color} />
                    <text x={n.kind === "page" ? 14 : 12} y={4}>{n.label}</text>
                  </g>
                );
              })}
            </g>
          </svg>
          {hover && !drag.current && hover.node.id !== selected && (
            <div className="map-tip" style={{ left: hover.x + 14, top: hover.y + 14 }}>
              <b>{hover.node.label}</b>
              <span className="muted">{kinds[hover.node.kind].label} · {domainOf(hover.node.domain).label}</span>
              {hover.node.description && <p>{hover.node.description}</p>}
            </div>
          )}
          <button className="adm-btn small map-reset" onClick={() => { setZoom({ x: 0, y: 0, k: 1 }); setMoved({}); }}>Recentrer</button>
        </div>
      )}
      {current && <Panel />}
    </section>
  );

  function Panel() {
    if (!current || !map) return null;
    return (
        <aside className="map-panel" ref={panel}>
          <header>
            <div>
              <h3>{current.label}</h3>
              <span className="map-tags">
                <span className="adm-pill">{kinds[current.kind].label}</span>
                <span className="adm-pill"><i className="map-dot" style={{ background: domainOf(current.domain).color }} /> {domainOf(current.domain).label}</span>
              </span>
            </div>
            <button className="adm-icon" onClick={() => choose(undefined)} aria-label="Fermer">✕</button>
          </header>
          <div className="map-panel-body">
          <div>
          <p>{current.description || <span className="muted">Pas de description dans docs/architecture.md.</span>}</p>
          {current.files.length > 0 && (
            <div className="map-links">
              <h4>Code</h4>
              <ul>
                {current.files.slice(0, 12).map((f) => (
                  <li key={f}>
                    <a href={repository + f} target="_blank" rel="noreferrer">{f}</a>
                  </li>
                ))}
                {current.files.length > 12 && <li className="muted">et {current.files.length - 12} autres fichiers</li>}
              </ul>
            </div>
          )}
          </div>
          {(["out", "in"] as const).map((side) => {
            const list = map.edges
              .filter((e) => (side === "out" ? e.from === current.id : e.to === current.id))
              .map((e) => ({ edge: e, other: byId.get(side === "out" ? e.to : e.from)! }))
              .sort((a, b) => kinds[a.other.kind].layer - kinds[b.other.kind].layer || a.other.label.localeCompare(b.other.label));
            if (list.length === 0) return null;
            return (
              <div key={side} className="map-links">
                <h4>{side === "out" ? "Ce qu'il utilise" : "Ce qui l'utilise"}</h4>
                <ul>
                  {list.map(({ edge, other }) => (
                    <li key={other.id}>
                      <button onClick={() => choose(other.id)}>
                        <i className="map-dot" style={{ background: domainOf(other.domain).color }} />
                        <span className="muted">{verbs[edge.kind][side === "out" ? 0 : 1]}</span> {other.label}
                      </button>
                    </li>
                  ))}
                </ul>
              </div>
            );
          })}
          </div>
        </aside>
    );
  }
}
