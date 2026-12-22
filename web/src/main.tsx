import { StrictMode, useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
// First: the games' own styles come after the arena's and refine them.
import "./styles.css";
import { Live } from "./pages/Live";
import { Replay } from "./pages/Replay";
import { BehaviorCasesPage, Bettors, Ranking, Replays, Schedule } from "./pages/Lists";
import { Stream } from "./pages/Stream";
import { Short } from "./pages/Short";
import { Admin, AdminSignInEvent, TokenKey } from "./pages/Admin";
import { ReportPage } from "./pages/AdminReports";
import { api, useResource } from "./api";
import { chooseLang, languages, setDefaultLang, t, useLang } from "./i18n";
// Last: the site's small-screen rules refine every page's styles.
import "./mobile.css";

// Hash routes: #/ (live), #/replays, #/replay/{id}[?action=n], #/schedule, #/ranking, #/bettors, #/behavior/{key}?model=…, and #/stream
// (1920x1080 broadcast scene for OBS, options after "?"), #/admin (operator, not linked), #/report/{id} (admin).
function useRoute() {
  const [hash, setHash] = useState(location.hash);
  useEffect(() => {
    const onChange = () => setHash(location.hash);
    addEventListener("hashchange", onChange);
    return () => removeEventListener("hashchange", onChange);
  }, []);
  const [path, query = ""] = hash.replace(/^#\/?/, "").split("?");
  return { parts: path.split("/"), query: new URLSearchParams(query) };
}

function App() {
  const { parts, query } = useRoute();
  const [page, id] = parts;
  if (page === "stream") return <Stream query={query} />;
  if (page === "short" && id) return <Short id={id} query={query} />;
  return <Site page={page} id={id} query={query} />;
}

/** Signed in to the administration in this browser tab. */
function useAdminSignedIn() {
  const [signedIn, setSignedIn] = useState(() => !!sessionStorage.getItem(TokenKey));
  useEffect(() => {
    const update = () => setSignedIn(!!sessionStorage.getItem(TokenKey));
    window.addEventListener(AdminSignInEvent, update);
    return () => window.removeEventListener(AdminSignInEvent, update);
  }, []);
  return signedIn;
}

function Site({ page, id, query }: { page: string; id?: string; query: URLSearchParams }) {
  const lang = useLang();
  const channel = useResource(api.channel, [], 300000);
  useEffect(() => setDefaultLang(channel.data?.language), [channel.data?.language]);
  const n = t().nav;
  const admin = useAdminSignedIn();
  // On a phone the menu is a strip that scrolls sideways: the current page stays in sight.
  const nav = useRef<HTMLElement>(null);
  useEffect(() => {
    const strip = nav.current;
    const active = strip?.querySelector<HTMLElement>("a.active");
    if (strip && active) strip.scrollLeft = active.offsetLeft - (strip.clientWidth - active.offsetWidth) / 2;
  }, [page, lang, admin]);
  const links: [string, string][] = [
    ["", n.live],
    ["schedule", n.schedule],
    ["replays", n.replays],
    ["ranking", n.ranking],
    ["bettors", n.bettors],
  ];
  return (
    <>
      <header className="top">
        <a className="logo" href="#/">
          AI <span>Arena</span>
        </a>
        <nav ref={nav}>
          {links.map(([path, label]) => (
            <a key={path} href={`#/${path}`} className={page === path || (page === "replay" && path === "replays") || (page === "behavior" && path === "ranking") ? "active" : ""}>
              {label}
            </a>
          ))}
          {/* Only once signed in to the administration in this tab. */}
          {admin && (
            <a href="#/admin" className={page === "admin" || page === "report" ? "active" : ""}>
              Admin
            </a>
          )}
          <a className="stream-link" href="#/stream" title={n.streamTitle}>
            {n.stream}
          </a>
        </nav>
        <span className="lang-switch">
          {languages.map((l) => (
            <button key={l} className={l === lang ? "active" : ""} onClick={() => chooseLang(l)}>
              {l.toUpperCase()}
            </button>
          ))}
        </span>
      </header>
      <main>
        {page === "" && <Live />}
        {page === "schedule" && <Schedule />}
        {page === "replays" && <Replays />}
        {page === "replay" && id && <Replay id={id} action={query.get("action") ?? undefined} />}
        {page === "ranking" && <Ranking />}
        {page === "bettors" && <Bettors />}
        {page === "behavior" && id && <BehaviorCasesPage indicator={decodeURIComponent(id)} query={query} />}
        {page === "admin" && <Admin />}
        {page === "report" && id && <ReportPage id={id} />}
      </main>
      <footer className="site-footer">
        {t().footer}
      </footer>
    </>
  );
}

createRoot(document.getElementById("root")!).render(
  <StrictMode>
    <App />
  </StrictMode>,
);
