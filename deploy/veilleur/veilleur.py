"""Says how much each player wants to speak, with the network of Awaike (https://github.com/MaelLyon/Awaike)
fed with our own signals, and shows the debates on the dashboard of Awaike. The game sends every value and
the whole debate each time, so a restart loses nothing.

    python veilleur.py --awaike path/to/Awaike [--signals signals.json] [--host 127.0.0.1] [--port 8787] [--network network.npz] [--data folder]

GET  /        the dashboard. It shows the secrets of the matches being played.
GET  /jury?parties=a,b  the debates of these matches for the daily opinion of Claude (jury.py)
GET  /comparaison  the configurations that evolve and give the floor (evolution.py); kept in --data.
GET  /health
POST /urges  {"signals": [{"name", "effect"}], "importances": [...], "players": [{"sensitivity", "values": [...], "player"?}],
              "match"?, "debate"?: {"seconds", "seats": [{"player", "name", "alive"}], "events": [{"kind", "seconds", "actor", "target", "text"}]}}
             -> {"urges": [0.93, 0.02, ...]}, one per player; above 0.5, the player wants to speak.
Set VEILLE_JETON to require "Authorization: Bearer <token>": mandatory beyond this machine."""
import argparse, collections, hashlib, hmac, json, math, os, re, sys, threading, time
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import parse_qs, urlsplit

import numpy as np

import evolution

HERE = os.path.dirname(os.path.abspath(__file__))
SIGNALS = os.path.join(HERE, "..", "..", "src", "AiArena.Games.Werewolf", "signals.json")
MAX_BYTES = 1024 * 1024
MATCHES, EVENTS = 20, 600                # kept for the dashboard
PLAYING_SECONDS, DEBATE_SECONDS = 1800, 240   # without news, the match then the debate are shown as over
OWN = {"/comparaison": ("compare.html", "text/html"), "/compare.js": ("compare.js", "text/javascript")}
LOCAL = ("127.0.0.1", "localhost", "::1")
TONES = {"accuse": "accuse", "question": "question", "defend": "defend", "mention": "mentionne"}
STREAMS = 10                             # dashboards open at the same time
PAGES = {"/": ("debat/tableau/index.html", "text/html"), "/tableau.js": ("debat/tableau/tableau.js", "text/javascript"), "/tableau.css": ("debat/tableau/tableau.css", "text/css"),
         "/onest.woff2": ("debat/tableau/onest.woff2", "font/woff2"), "/moteur.js": ("poc_taches/front/moteur.js", "text/javascript")}


class BadRequest(ValueError):
    pass


def build(awaike, signals, saved=None):
    """saved: file of an already trained network; trained and written there when missing or made for other signals."""
    sys.path[:0] = [os.path.join(awaike, "debat"), os.path.join(awaike, "poc_taches")]
    import choix, moteur, veille

    class Network(moteur.ReseauDebat):
        """Awaike's debate network with our inputs instead of its nine signals."""

        def __init__(s):
            # A saved network is used again only with the same signals and the same version of the engine.
            s.key = hashlib.sha256(json.dumps([[x["name"], x["effect"]] for x in signals]).encode())
            for module in (moteur, veille):
                with open(module.__file__, "rb") as f:
                    s.key.update(f.read())
            s.key = s.key.hexdigest()
            veille.Reseau.__init__(s, {"entrees": {x["name"]: {"effet": "baisse" if x["effect"] == "down" else "hausse"} for x in signals}}, [16])

        def _pre(s):
            if saved and os.path.isfile(saved):
                with np.load(saved) as f:
                    if str(f["key"]) == s.key:
                        return {k: f[k] for k in f.files if k != "key"}, None
            p, replay = super()._pre()
            if saved:
                np.savez(saved, key=s.key, **p)
            return p, replay

    network = Network()
    # What learns from real choices, with our signals: the formula, corrected by a small network that compares the candidates.
    described = moteur.lire_signaux({x["name"]: {"effet": "baisse" if x["effect"] == "down" else "hausse", "importance": x["importance"]} for x in signals}, False)
    network.choix, network.learner = choix, lambda: moteur.Cerveau(**described)
    return network


def clean(match):
    return re.sub(r"[^a-zA-Z0-9_-]", "", str(match))[:60]


def numbers(values, count, low, high, name):
    if not isinstance(values, list) or len(values) != count or not all(
            isinstance(v, (int, float)) and not isinstance(v, bool) and math.isfinite(v) and low <= v <= high for v in values):
        raise BadRequest(f"{name}: {count} numbers from {low} to {high} expected")
    return values


class Match:
    """What the dashboard shows of a match, in the words its pages expect."""

    def __init__(s, id):
        s.id, s.seen, s.created, s.last, s.number, s.history, s.seats, s.pending = id, 0, time.time(), time.time(), 0, [], {}, None
        s.counts, s.messages = {"paroles": 0, "passes": 0, "sondages": 0}, 0

    def follow(s, debate, lines, reasons):
        """lines: {player: {"P", "X", "A", "S"}} for the candidates of this turn."""
        s.last = time.time()
        for seat in debate["seats"]:
            s.seats[seat["player"]] = {"nom": seat["name"], "vivant": seat["alive"], "humain": False, "sensibilite": s.seats.get(seat["player"], {}).get("sensibilite", 0.5)}
        name = lambda p: s.seats[p]["nom"] if p in s.seats else "?"
        for player, line in lines.items():
            if player in s.seats:
                s.seats[player]["sensibilite"] = line["S"]
        events, s.seen = debate["events"][s.seen:], len(debate["events"])
        for e in events:
            kind, actor, h = e["kind"], name(e["actor"]), {}
            if kind == "message":
                h, s.messages = {"type": "message", "auteur": actor, "texte": e.get("text") or "", "prive": None,
                                  "vise": {name(m["player"]): TONES.get(m["tone"], "mentionne") for m in e.get("mentions") or []}}, s.messages + 1
            elif kind == "pass":
                h = {"type": "passe", "joueur": actor}
            elif kind == "vote":
                h, s.messages = {"type": "vote", "auteur": actor, "cible": None if e.get("target") is None else name(e["target"])}, 0
            elif kind == "out":
                h, s.messages = {"type": "elimination", "joueur": actor}, 0
            else:
                continue
            if kind in ("message", "pass") and s.pending:
                if s.pending[1] == actor:
                    h["reponse_a"] = s.pending[0]
                s.counts["paroles" if kind == "message" else "passes"] += 1
                s.pending = None
            s.add(h, e["seconds"])
        named = {name(p): line for p, line in lines.items()}
        best = max(named, key=lambda n: named[n]["P"])
        eager = named[best]["P"] > 0.5
        if not events and not eager:
            return
        if not events:
            s.add({"type": "tic"}, debate["seconds"])
        s.history[-1]["lignes"] = named
        if eager:
            s.history[-1]["decision"] = {"decision": "parler", "id": f"{s.id}-{s.number}", "joueur": best, "envie": named[best]["P"], "raisons": reasons(named[best])}
            s.pending = (f"{s.id}-{s.number}", best)

    def add(s, h, seconds):
        s.number += 1
        s.history.append({"n": s.number, "t": round(seconds, 2), "decision": {"decision": "attendre"}, "lignes": None, **h})
        del s.history[:-EVENTS]

    def over(s):
        return time.time() - s.last > PLAYING_SECONDS

    def state(s, since):
        talking = time.time() - s.last < DEBATE_SECONDS
        return {"partie": s.id, "debat": talking, "paroles": s.messages, "max_paroles": "∞", "attendu": s.pending[1] if s.pending and talking else None, "compte": s.counts,
                "votes": {}, "joueurs": [s.seats[p] for p in sorted(s.seats)], "historique": [h for h in s.history if h["n"] > since], "finie": s.over(), "essai": False}


class Service:
    def __init__(s, awaike, signals, saved=None, data=None, evolve=True, opinion=None):
        s.labels, s.matches = [x.get("label", x["name"]) for x in signals], {}
        s.changed, s.number, s.streams = threading.Condition(), 0, 0         # wakes the open dashboards
        s.started, s.durations = time.time(), collections.deque(maxlen=500)
        s.importances = [x["importance"] for x in signals]
        s.signals = [(x["name"], x["effect"]) for x in signals]
        s.network = build(awaike, signals, saved)
        s.evolution = evolution.Evolution(s.network, signals, evolution.load_seeds(os.path.join(HERE, "variants.json"), [x["name"] for x in signals]), data, evolve, opinion)

    def urges(s, d):
        sent = d.get("signals")
        if not isinstance(sent, list) or [(x.get("name"), x.get("effect")) if isinstance(x, dict) else None for x in sent] != s.signals:
            raise BadRequest("the signals differ from those this service was started with: restart it with the same signals.json")
        n, players = len(s.signals), d.get("players")
        if not isinstance(players, list) or not 1 <= len(players) <= 100 or not all(isinstance(p, dict) for p in players):
            raise BadRequest("players: a list of 1 to 100 objects expected")
        importances = numbers(d.get("importances"), n, 0.05, 1, "importances")
        X = np.array([numbers(p.get("values"), n, 0, 1, "values") for p in players], float)
        S = np.array([numbers([p.get("sensitivity")], 1, 0, 1, "sensitivity")[0] for p in players], float)
        start = time.perf_counter()
        A = np.tile(np.array(importances, float), (len(players), 1))
        id = clean(d.get("match"))
        try:
            main = s.evolution.main(id) if s.evolution.on else None
            P = s.evolution.urges(main, X, S) if main else s.network.envies(X, A, S)
            if main:
                importances = [main["importances"][n] for n, _ in s.signals]
        except Exception as e:
            print("evolution:", repr(e), file=sys.stderr, flush=True)
            P = s.network.envies(X, A, S)
        s.durations.append((time.perf_counter() - start) * 1000)
        if d.get("debate"):
            # The dashboard never costs a debate its answer.
            try:
                s.show(d, importances, players, P)
            except Exception as e:
                print("dashboard:", repr(e), file=sys.stderr, flush=True)
            s.evolution.turns.put((id, d["debate"], [p["player"] for p in players], X, S))
        return {"urges": [round(float(p), 4) for p in P]}

    def show(s, d, importances, players, P):
        lines = {p["player"]: {"P": round(float(u), 3), "X": p["values"], "A": importances, "S": p["sensitivity"]} for p, u in zip(players, P)}

        def reasons(line):
            weights = [a * x if e == "up" else 0 for a, x, (_, e) in zip(importances, line["X"], s.signals)]
            top = sorted(range(len(weights)), key=lambda i: -weights[i])[:2]
            return [s.labels[i] for i in top if weights[i] >= 0.1] or ["un peu de tout"]

        with s.changed:
            id = clean(d.get("match"))
            match = s.matches.pop(id, None) or Match(id)
            s.matches[id] = match                       # the most recent last
            while len(s.matches) > MATCHES:
                del s.matches[next(iter(s.matches))]
            match.follow(d["debate"], lines, reasons)
            s.number += 1
            s.changed.notify_all()

    def describe(s):
        """What gives the floor, for the dashboard: the formula, corrected or not by what it has learned, or the starting network."""
        main = s.evolution.main() if s.evolution.on else None
        if main and main["engine"] != "network":
            return {"formule": True, "version": 0, "versions": [0], "oui": 0, "non": 0, "choix": 0, "minimum": 20, "minimum_choix": s.network.choix.MINIMUM_CHOIX, "signaux": {n: label for (n, _), label in zip(s.signals, s.labels)},
                    "importances": [main["importances"][n] for n, _ in s.signals], "signe": s.network.signe.tolist(), "leve": [], "controles": {}, "suite": [], "correction": main.get("net")}
        p, layers = s.network.p, len(s.network.couches)
        return {"version": 0, "versions": [0], "oui": 0, "non": 0, "minimum": 20, "signaux": {n: label for (n, _), label in zip(s.signals, s.labels)}, "importances": [s.evolution.main()["importances"][n] for n, _ in s.signals] if s.evolution.on else s.importances, "signe": s.network.signe.tolist(),
                "controles": {}, "suite": [], "p0": None,
                "p": {"U": [p[f"U{i}"].tolist() for i in range(layers)], "u": [p[f"u{i}"].tolist() for i in range(layers)], "V": p["V"].tolist(), "v": float(p["v"])}}

    def instant(s, wanted, known, since):
        """What a dashboard must show now: (match shown, state). To call while holding "changed"."""
        # Real matches first, the most recent first: the page follows the first one still being played.
        found = sorted(reversed(s.matches.values()), key=lambda m: m.id.startswith("uat-"))
        listed = [{"partie": m.id, "finie": m.over(), "essai": False, "cree": round(m.created), "joueurs": len(m.seats), "evenements": m.number, **m.counts} for m in found]
        id = wanted if wanted in s.matches else next((m["partie"] for m in listed if not m["finie"]), listed[0]["partie"] if listed else None)
        d = sorted(s.durations)
        health = {"ok": True, "version": 0, "retours": 0, "parties": sum(not m["finie"] for m in listed), "mode": "local", "nom": None, "depuis": round(time.time() - s.started), "maintenant": round(time.time(), 2),
                  "calcul_ms": {"moyen": round(sum(d) / len(d), 2), "p95": round(d[int(len(d) * 0.95)], 2)} if d else None, "usage": {}, "limites": {"parties": MATCHES, "evenements_mois": None}, "conserve": False}
        return id, {"service": health, "parties": listed, "suivi": s.matches[id].state(since if id == known else 0) if id else None}


def handler(service, token=None, awaike=None):
    class Handler(BaseHTTPRequestHandler):
        protocol_version = "HTTP/1.1"
        timeout = 60

        def answer(s, code, d):
            body = json.dumps(d).encode()
            s.send_response(code)
            s.send_header("Content-Type", "application/json")
            s.send_header("Content-Length", str(len(body)))
            s.end_headers()
            s.wfile.write(body)

        def body(s):
            # .NET sends JSON chunked unless told otherwise.
            if "chunked" in (s.headers.get("Transfer-Encoding") or "").lower():
                parts, total = [], 0
                while size := int(s.rfile.readline(100).split(b";")[0], 16):
                    total += size
                    if total > MAX_BYTES:
                        return None
                    parts.append(s.rfile.read(size))
                    s.rfile.readline(100)
                while s.rfile.readline(1000).strip():
                    pass
                return b"".join(parts)
            size = int(s.headers.get("Content-Length") or 0)
            return s.rfile.read(size) if 0 <= size <= MAX_BYTES else None

        def page(s, path):
            file, kind = OWN[path] if path in OWN else PAGES[path]
            with open(os.path.join(HERE if path in OWN else awaike, file), "rb") as f:
                body = f.read()
            s.send_response(200)
            for k, v in (("Content-Type", kind + "; charset=utf-8"), ("Content-Length", str(len(body))), ("Cache-Control", "no-cache"), ("X-Content-Type-Options", "nosniff"), ("Referrer-Policy", "no-referrer"),
                         ("Content-Security-Policy", "default-src 'none'; script-src 'self'; connect-src 'self'; style-src 'self' 'unsafe-inline'; img-src data:; font-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'")):
                s.send_header(k, v)
            s.end_headers()
            s.wfile.write(body)

        def stream(s, query):
            """The live dashboard: one "data:" line per change, a sign of life every 15 s."""
            get = lambda name: query.get(name, [""])[0]
            wanted, known, since = get("partie"), get("connue") or None, int(get("depuis")) if re.fullmatch("[0-9]{1,12}", get("depuis")) else 0
            with service.changed:
                full = service.streams >= STREAMS
                service.streams += not full
            if full:
                return s.answer(429, {"erreur": "trop de tableaux de bord ouverts"})
            try:
                s.close_connection = True
                s.send_response(200)
                for k, v in (("Content-Type", "text/event-stream; charset=utf-8"), ("Cache-Control", "no-store"), ("Connection", "close")):
                    s.send_header(k, v)
                s.end_headers()
                sent = None
                while True:
                    with service.changed:
                        if service.number == sent:
                            service.changed.wait(15)
                        news = service.number != sent
                        if news:
                            sent = service.number
                            id, state = service.instant(wanted, known, since)
                            history = state["suivi"]["historique"] if id else []
                            known, since = id, history[-1]["n"] if history else since if id == known else 0
                    s.wfile.write(b"data: " + json.dumps(state, ensure_ascii=False).encode() + b"\n\n" if news else b": alive\n\n")
                    s.wfile.flush()
            except (ConnectionError, TimeoutError):
                pass
            finally:
                with service.changed:
                    service.streams -= 1

        def allowed(s):
            return not token or hmac.compare_digest((s.headers.get("Authorization") or "").encode(), f"Bearer {token}".encode())

        def foreign(s):
            """Another site open in the same browser must not read the service."""
            host, origin = s.headers.get("Host") or "", s.headers.get("Origin")
            return (not token and urlsplit("//" + host).hostname not in LOCAL) or bool(origin and urlsplit(origin).netloc != host)

        def do_GET(s):
            u = urlsplit(s.path)
            if u.path == "/health":
                return s.answer(200, {"ok": True, "signals": len(service.signals)})
            if s.foreign():
                return s.answer(403, {"erreur": "adresse ou origine refusée"})
            if awaike and (u.path in PAGES or u.path in OWN):
                return s.page(u.path)
            if not s.allowed():
                return s.answer(401, {"erreur": "jeton absent ou incorrect"})
            if u.path == "/flux":
                return s.stream(parse_qs(u.query))
            if u.path == "/comparaisons":
                with service.evolution.lock:
                    d = service.evolution.read({n: label for (n, _), label in zip(service.signals, service.labels)})
                return s.answer(200, d)
            if u.path == "/jury":
                with service.evolution.lock:
                    d = service.evolution.dossier(set(parse_qs(u.query).get("parties", [""])[0].split(",")), {n: label for (n, _), label in zip(service.signals, service.labels)})
                return s.answer(200, d)
            if u.path == "/reseau":
                return s.answer(200, service.describe())
            s.answer(404, {"erreur": "adresse inconnue"})

        def do_POST(s):
            try:
                raw = s.body()
            except ValueError:
                raw = None
            if raw is None:
                s.close_connection = True
                return s.answer(413, {"error": "unreadable or too long"})
            if s.foreign():
                return s.answer(403, {"error": "address or origin refused"})
            if not s.allowed():
                return s.answer(401, {"error": "missing or wrong token"})
            if s.path != "/urges":
                return s.answer(404, {"error": "unknown address", "erreur": "ce réglage se change dans le code du jeu, pas ici"})
            try:
                d = json.loads(raw)
                if not isinstance(d, dict):
                    raise BadRequest("a JSON object is expected")
                s.answer(200, service.urges(d))
            except BadRequest as e:
                s.answer(400, {"error": str(e)})
            except ValueError:
                s.answer(400, {"error": "invalid JSON"})

        def log_message(s, *a):
            pass

    return Handler


def main():
    a = argparse.ArgumentParser()
    a.add_argument("--awaike", default=os.environ.get("AWAIKE_DIR"))
    a.add_argument("--signals", default=SIGNALS)
    a.add_argument("--host", default="127.0.0.1")
    a.add_argument("--port", type=int, default=8787)
    a.add_argument("--network", help="file that keeps the trained network")
    a.add_argument("--data", help="folder that keeps the matches and the configurations")
    a.add_argument("--train-only", action="store_true")
    a = a.parse_args()
    token = os.environ.get("VEILLE_JETON")
    if not a.awaike or not os.path.isfile(os.path.join(a.awaike, "debat", "moteur.py")):
        raise SystemExit("Give the folder of a clone of Awaike with --awaike or AWAIKE_DIR.")
    if not a.train_only and a.host not in LOCAL and not token:
        raise SystemExit("Refusing to listen beyond this machine without a token: set VEILLE_JETON.")
    with open(a.signals, encoding="utf-8") as f:
        signals = json.load(f)
    print(f"Preparing the network on {len(signals)} signals (about 15 s the first time)...", flush=True)
    service = Service(a.awaike, signals, a.network, a.data, os.environ.get("VEILLEUR_EVOLUTION", "on") != "off", os.environ.get("VEILLEUR_AVIS"))
    if a.train_only:
        return
    threading.Thread(target=service.evolution.work, daemon=True).start()
    server = ThreadingHTTPServer((a.host, a.port), handler(service, token, a.awaike))
    print(f"Ready: http://{a.host}:{a.port}/health", flush=True)
    server.serve_forever()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
