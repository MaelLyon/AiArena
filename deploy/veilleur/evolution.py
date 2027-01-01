"""Settings that evolve: a population of configurations is graded on the debates really played, the bad ones leave,
the best ones have children, and the best proven one gives the floor. No model is called.

Each turn is kept with its signals and what followed, so any configuration, even a new one, can be graded on past
matches: who would it have asked? The grade (0 to 100) of a match has three parts:
  impact   40 %  agree with the choices that made others react, disagree with the players who passed;
  answer   30 %  ask one of the players who have just been accused or questioned;
  balance  30 %  ask those who have spoken least in this debate.
Once a day Claude reads the debates and says who should speak, before seeing what follows (jury.py). His verdicts
then count for half of the grade, and he chooses who stays, the main one and the children. Without him, the rules do it.
The verdicts given with hindsight, before 2027-01-02, are kept apart: they no longer count once there are blind ones.
It grades choices, not debates: after another choice, the debate would have gone another way. That is why the main
configuration is also judged on its own matches, and leaves if they are worse."""
import json, os, queue, random, sys, threading, time, urllib.request

import numpy as np

import jury

SIZE = 12                     # configurations alive, the starting one included: it never leaves
WINDOW, KEPT = 30, 300        # matches used to grade, matches kept on disk
IDLE = 900                    # seconds without news after which a match is over
DAILY_HOUR = 3                # UTC: the evening matches are over
DAILY_MATCHES = 3             # the big sort waits for this many new matches
BAD, BAD_MAX = 5, 2           # points under the median to leave after one match, and how many may leave
PROOF, MARGIN = 5, 3          # matches played since its birth, and points ahead, to become the main one
FALL = 0.12                   # drop of the real impact that sends the main one back
TIE = 0.02                    # the game draws lots between urges this close
WEIGHTS = np.array([0.4, 0.3, 0.3])
JOURNAL = 200
JURY_MATCHES, JURY_MOMENTS = 8, 12   # matches shown to Claude at once, disputed turns of each
JURY_AGREED = 6               # and turns where they all agree, drawn at random
JURY_PROOF = 3                # matches since its birth for Claude to make it the main one
JURY_EVERY, JURY_SILENCE = 600, 36 * 3600   # seconds between two looks for his opinion; without one for that long, the rules sort


def load_seeds(path, names):
    with open(path, encoding="utf-8") as f:
        seeds = json.load(f)
    for v in seeds:
        if set(v.get("importances", {})) - set(names) or v["engine"] not in ("network", "formula") or not all(0.05 <= a <= 1 for a in v.get("importances", {}).values()):
            raise SystemExit(f"{path}: configuration {v['name']!r} is not valid")
    return seeds


class Match:
    """The turns of a match, in memory. On disk: one line a turn, never rewritten."""

    def __init__(s, id, main, start):
        s.id, s.main, s.start, s.last, s.seen, s.turns, s.names, s.text = id, main, start, start, 0, [], {}, []
        s.open = False                   # the player asked has not answered yet
        s.said, s.waiting = {}, []       # messages of each player in this debate; messages whose effect is not known yet

    def add(s, line, X):
        """line: {"t", "sec", "players", "S", "events": [[kind, actor, [players it is about], target, text]], "names"?}"""
        for kind, actor, about, *more in line["events"]:
            s.text.append([kind, actor, *(more or [None, ""])])      # matches recorded before the texts were kept
            if kind in ("message", "pass") and s.open and actor in s.turns[-1]["players"]:
                s.open = False
                s.turns[-1]["actual"] = actor
                if kind == "pass":
                    s.turns[-1]["impact"] = 0.0
                else:
                    s.waiting.append([actor, s.turns[-1], 0])
            if kind == "message":
                for w in s.waiting:
                    if w[0] != actor:
                        w[2] += 1
                        w[1]["impact"] = 1.0 if w[0] in about else w[1]["impact"] or 0.4
                s.waiting = [w for w in s.waiting if w[2] < 2 and w[1]["impact"] != 1.0]
                s.said[actor] = s.said.get(actor, 0) + 1
            elif kind in ("vote", "out"):       # the next message belongs to another debate
                s.open, s.said, s.waiting = False, {}, []
        s.seen += len(line["events"])
        s.last = line["t"]
        s.names.update({int(k): v for k, v in line.get("names", {}).items()})
        s.turns.append({"sec": line["sec"], "players": line["players"], "S": np.array(line["S"], np.float32), "X": X, "said": [s.said.get(p, 0) for p in line["players"]], "actual": None, "impact": None, "after": s.seen})
        s.open = True


class Evolution:
    def __init__(s, network, signals, seeds=(), folder=None, on=True, opinion=None):
        s.opinion, s.received = opinion, None        # where Claude leaves his opinion; the last one read
        s.network, s.folder, s.on, s.matches, s.cache = network, folder, on, {}, {}
        # A debate never waits for a grade: urges() takes no lock, and its turns are noted by the worker.
        s.lock, s.turns, s.pinned = threading.RLock(), queue.Queue(), {}
        s.names, s.up = [x["name"] for x in signals], np.array([x["effect"] == "up" for x in signals])
        s.importances = {x["name"]: x["importance"] for x in signals}
        s.hot = [s.names.index(n) for n in ("accused", "questioned") if n in s.names]
        s.state = {"next": 1, "main": 0, "population": [], "journal": [], "sorted": [], "fresh": 0, "day": None, "banned": [], "mains": [], "verdicts": {}, "blind": {}, "debates": {}, "jury": {"dossier": 0, "t": 0, "why": ""}}
        if folder:
            os.makedirs(os.path.join(folder, "parties"), exist_ok=True)
            if os.path.exists(s._file()):
                with open(s._file(), encoding="utf-8") as f:
                    s.state.update(json.load(f))
                # What was learned with other signals no longer applies.
                s.state["population"] = [g for g in s.state["population"] if g.get("signals", s.names) == s.names]
                for g in s.state["population"]:       # signals may have been added or removed since
                    g["importances"] = {n: g["importances"].get(n, a) for n, a in s.importances.items()}
                    if g["id"] == 0:
                        g["importances"] = dict(s.importances)
            s._load()
        if not s.state["population"]:
            s._born("Départ", "network", {}, 0, origin="départ", id=0)
            for v in seeds:
                s._born(v["name"], v["engine"], v.get("importances", {}), v.get("sensitivity", 0), origin="départ")
            s._refill()
            s._save()

    # ----- configurations -----
    def _born(s, name, engine, importances, sensitivity, origin, parents=(), id=None):
        if id is None:
            id, s.state["next"] = s.state["next"], s.state["next"] + 1
        g = {"id": id, "name": name or f"N° {id}", "engine": engine, "sensitivity": round(float(sensitivity), 2), "importances": {**s.importances, **{k: round(float(a), 2) for k, a in importances.items()}},
             "origin": origin, "parents": list(parents), "born": time.time()}
        s.state["population"].append(g)
        return g

    def get(s, id):
        return next((g for g in s.state["population"] if g["id"] == id), None)

    def main(s, match=None):
        """The configuration that gives the floor: the same for a whole match."""
        m = s.matches.get(match)
        g = s.pinned.get(match) or (m and s.get(m.main)) or s.get(s.state["main"]) or s.get(0)
        if match and match not in s.pinned:
            s.pinned[match] = g
            while len(s.pinned) > 20:
                del s.pinned[next(iter(s.pinned))]
        return g

    def urges(s, g, X, S):
        A = np.tile(np.array([g["importances"][n] for n in s.names]), (len(X), 1))
        S = np.clip(S + g["sensitivity"], 0, 1)
        if g["engine"] == "network":
            return s.network.envies(X, A, S)
        choix = s.network.choix
        notes = choix.formule(X, A, S, np.where(s.up, 1, -1))
        if g["engine"] == "learned":             # compares the candidates: X must hold those of one turn
            notes = notes + choix.Reseau(len(s.names), {k: np.array(v) for k, v in g["net"].items()}).corriger(X, notes)
        return choix.envie(notes)

    def sane(s, g):
        """Quiet when nothing happens, awake when spoken to."""
        X = np.zeros((1 + len(s.hot), len(s.names)))
        for i, j in enumerate(s.hot):
            X[i + 1, j] = 1
        P = np.concatenate([s.urges(g, x[None], np.array([0.5])) for x in X])        # each one alone, not candidates of a same turn
        return P[0] < 0.4 and (P[1:] > 0.5).all()

    def _child(s):
        """Most children mix two good parents and change a little; one in three dares more."""
        g = np.random.default_rng([s.state["next"], len(s.state["journal"])])
        ranked = sorted(s.state["population"], key=lambda x: -s.grade(x)["grade"]) if s._graded() else s.state["population"]
        pool = ranked[:max(2, len(ranked) // 2)]
        for _ in range(50):
            a, b = (pool[int(g.integers(len(pool)))] for _ in range(2))
            bold = g.random() < 1 / 3
            genes = {n: (a if g.random() < 0.5 else b)["importances"][n] for n in s.names}
            for n in s.names:
                if g.random() < (0.3 if bold else 0.15):
                    genes[n] = g.uniform(0.05, 1) if bold and g.random() < 0.5 else np.clip(genes[n] * np.exp(g.normal(0, 0.7 if bold else 0.25)), 0.05, 1)
            engine = "network" if (a if g.random() < 0.5 else b)["engine"] == "network" else "formula"
            if bold and g.random() < 0.3:
                engine = "formula" if engine == "network" else "network"
            sensitivity = np.clip((a["sensitivity"] + b["sensitivity"]) / 2 + g.normal(0, 0.15 if bold else 0.04), -0.4, 0.4)
            if s.sane({"engine": engine, "sensitivity": sensitivity, "importances": genes}):
                return s._born(None, engine, genes, sensitivity, "audacieuse" if bold else "croisement", sorted({a["id"], b["id"]}))
        return None

    def _refill(s):
        new = []
        while len(s.state["population"]) < SIZE and (c := s._child()):
            new.append(c)
        return new

    # ----- grades -----
    def _graded(s):
        return [m for m in s.matches.values() if any(t["impact"] is not None for t in m.turns)]

    def choices(s, g, m):
        """Who this configuration would have asked at each turn of the match: index among the candidates, or None."""
        key = (g["id"], m.id, len(m.turns), m.seen, "choices")
        if key in s.cache or not m.turns:
            return s.cache.get(key, [])
        if g["engine"] == "learned":
            P = np.concatenate([s.urges(g, t["X"].astype(float), t["S"].astype(float)) for t in m.turns])
        else:
            P = s.urges(g, np.concatenate([t["X"] for t in m.turns]).astype(float), np.concatenate([t["S"] for t in m.turns]).astype(float))
        out, k = [], 0
        for t in m.turns:
            p, k = P[k:k + len(t["players"])], k + len(t["players"])
            i = int(np.argmax(p)) if p.max() > 0.5 else None
            if i is not None and t["actual"] is not None:
                j = t["players"].index(t["actual"])
                if p[j] > 0.5 and p[j] >= p[i] - TIE:
                    i = j
            out.append(i)
        s.cache[key] = out
        return out

    def _match_grade(s, g, m):
        """-> the three parts, from 0 to 1, or nan when the match says nothing about one"""
        key = (g["id"], m.id, len(m.turns), m.seen)
        if key not in s.cache:
            known = [t["impact"] for t in m.turns if t["impact"] is not None]
            usual, parts = np.mean(known) if known else 0, ([], [], [])
            for t, i in zip(m.turns, s.choices(g, m)):
                if t["impact"] is not None:
                    parts[0].append(t["impact"] if i is not None and t["players"][i] == t["actual"] else usual)
                hot = np.flatnonzero(t["X"][:, s.hot].max(1) >= 0.95) if s.hot else []
                if len(hot):
                    parts[1].append(i in hot)
                least, most = min(t["said"]), max(t["said"])
                if most > least:
                    parts[2].append(0 if i is None else (most - t["said"][i]) / (most - least))
            s.cache[key] = np.array([np.mean(p) if p else np.nan for p in parts])
        return s.cache[key]

    def grade(s, g, matches=None):
        """-> {"grade", "parts", "each": {match: grade}} on the matches given, else on the latest ones"""
        M = matches if matches is not None else s._graded()
        if not M:
            return {"grade": 0, "parts": [0, 0, 0], "each": {}}
        T = np.array([s._match_grade(g, m) for m in M])
        usual = np.array([np.nanmean(c) if not np.isnan(c).all() else 0 for c in T.T])
        T = np.where(np.isnan(T), usual, T)
        each = 100 * T @ WEIGHTS
        for i, m in enumerate(M):
            a = s.agreement(g, [m])
            if a is not None:
                each[i] = (each[i] + 100 * a) / 2
        return {"grade": round(float(each.mean()), 1), "parts": [round(100 * float(x)) for x in T.mean(0)], "each": {m.id: round(float(x), 1) for m, x in zip(M, each)}}

    def moments(s, m):
        """The turns Claude judges: the most disputed, and some where all the configurations agree, drawn at random."""
        L, agreed = [], []
        for i, t in enumerate(m.turns):
            if t["impact"] is not None:
                asked = [s._asked(g, m, i) for g in s.state["population"]]
                if len(set(asked)) > 1:
                    L.append((max(map(asked.count, asked)), i))
                else:
                    agreed.append(i)
        return sorted([i for _, i in sorted(L)[:JURY_MOMENTS]] + random.Random(m.id).sample(agreed, min(JURY_AGREED, len(agreed))))

    def _asked(s, g, m, i):
        c = s.choices(g, m)[i]
        return jury.NOBODY if c is None else m.names.get(m.turns[i]["players"][c], "?")

    def agreement(s, g, matches):
        """Share of the verdicts of Claude that this configuration follows, or None. One that learned from verdicts is judged on later matches only."""
        verdicts = s.state["blind"] or s.state["verdicts"]
        L = [s._asked(g, m, int(i)) == name for m in matches if g["engine"] != "learned" or m.start > g["born"] for i, name in verdicts.get(m.id, {}).items() if int(i) < len(m.turns)]
        return sum(L) / len(L) if L else None

    def real(s, id):
        """What the matches led by this configuration really gave: mean impact, matches"""
        L = [np.mean([t["impact"] for t in m.turns if t["impact"] is not None]) for m in s._graded() if m.main == id]
        return (float(np.mean(L)) if L else None), len(L)

    # ----- a turn of a debate -----
    def follow(s, id, debate, players, X, S):
        """uat plays at random: nothing to learn from it."""
        if id.startswith("uat-"):
            return
        now, m = time.time(), s.matches.get(id)
        path = s.folder and os.path.join(s.folder, "parties", id + ".jsonl")
        head = None
        if not m:
            m = s.matches[id] = Match(id, s.main(id)["id"], now)
            head = {"signals": s.names, "main": m.main, "start": now}
        line = {"t": round(now), "sec": round(debate["seconds"]), "players": list(players), "S": [round(float(x), 3) for x in S],
                "events": [[e["kind"], e["actor"], [x["player"] for x in e.get("mentions") or []], e.get("target"), e.get("text") or ""] for e in debate["events"][m.seen:]]}
        if head:
            line["names"] = {p["player"]: p["name"] for p in debate["seats"]}
        m.add(line, X.astype(np.float32))
        if path:
            with open(path, "a", encoding="utf-8") as f:
                for x in ([head] if head else []) + [{**line, "X": [[round(float(v), 3) for v in r] for r in X]}]:
                    f.write(json.dumps(x, ensure_ascii=False, separators=(",", ":")) + "\n")

    def _load(s):
        folder = os.path.join(s.folder, "parties")
        for file in sorted((f for f in os.listdir(folder) if f.endswith(".jsonl")), key=lambda f: os.path.getmtime(os.path.join(folder, f)))[-WINDOW:]:
            try:
                with open(os.path.join(folder, file), encoding="utf-8") as f:
                    head = json.loads(f.readline())
                    if head["signals"] != s.names:
                        continue                 # recorded with other signals: cannot be graded any more
                    m = Match(file[:-6], head["main"], head["start"])
                    for x in f:
                        try:
                            x = json.loads(x)
                        except ValueError:
                            break                # stopped while writing
                        m.add(x, np.array(x["X"], np.float32))
                    s.matches[m.id] = m
            except (ValueError, KeyError, OSError) as e:
                print("match ignored:", file, repr(e), file=sys.stderr, flush=True)

    def _file(s):
        return os.path.join(s.folder, "evolution.json")

    def _save(s):
        del s.state["journal"][:-JOURNAL], s.state["sorted"][:-KEPT]
        for k in ("verdicts", "blind", "debates"):
            s.state[k] = {m: v for m, v in s.state[k].items() if m in s.matches}
        if s.folder:
            with open(s._file() + ".tmp", "w", encoding="utf-8") as f:
                json.dump(s.state, f, ensure_ascii=False)
            os.replace(s._file() + ".tmp", s._file())

    def work(s):
        """The thread that notes the turns and sorts, one thing at a time."""
        ticked, asked = time.time(), 0
        while True:
            try:
                turn = s.turns.get(timeout=5)
            except queue.Empty:
                turn = None
            try:
                if not turn and s.on and s.opinion and time.time() - asked >= JURY_EVERY:
                    asked = time.time()
                    s.received = s._fetch()
                with s.lock:
                    if turn:
                        s.follow(*turn)
                    elif time.time() - ticked >= 60:
                        ticked = time.time()
                        s.tick()
            except Exception as e:
                print("evolution:", repr(e), file=sys.stderr, flush=True)

    # ----- the opinion of Claude -----
    def _fetch(s):
        try:
            with urllib.request.urlopen(s.opinion, timeout=10) as r:
                return jury.read(json.loads(r.read(500_000)), s.names)
        except urllib.error.HTTPError as e:
            if e.code != 404:                        # 404: no opinion yet
                print("opinion:", repr(e), file=sys.stderr, flush=True)
        except (OSError, ValueError) as e:
            print("opinion:", repr(e), file=sys.stderr, flush=True)

    def eligible(s):
        """Those Claude may make the main one."""
        return [g["id"] for g in s.state["population"] if g["id"] not in s.state["banned"] and (s._safe(g) or sum(m.start > g["born"] for m in s._graded()) >= JURY_PROOF)]

    def dossier(s, matches, labels):
        """What Claude judges: the debates of these matches he has not judged blind yet, and the configurations."""
        now = time.time()
        M = sorted((m for m in s._graded() if m.id in matches and m.id not in s.state["blind"] and now - m.last >= IDLE), key=lambda m: m.start)[-JURY_MATCHES:]
        shown, about = [], {}
        for m in M:
            about[m.id] = s.moments(m)
            name = lambda p: m.names.get(p, "?") if p is not None else None
            shown.append({"match": m.id, "events": [[k, name(a), name(b), text] for k, a, b, text in m.text],
                          "moments": [{"id": f"{m.id}:{i}", "after": m.turns[i]["after"], "sec": m.turns[i]["sec"], "options": [name(p) for p in m.turns[i]["players"]] + [jury.NOBODY]} for i in about[m.id]]})
        L = s.read(labels)["population"]
        for c in L:
            g = s.get(c["id"])
            c["importances"], c["choices"] = g["importances"], {f"{m.id}:{i}": s._asked(g, m, i) for m in M for i in about[m.id]}
            c["changes"] = [[n, g["importances"][n], a] for n, a in sorted(s.importances.items(), key=lambda x: -abs(g["importances"][x[0]] - x[1])) if abs(g["importances"][n] - a) >= 0.05]
        led = []
        for id in sorted({m.main for m in s._graded()}):
            value, n = s.real(id)
            notes = [s.state["debates"][m.id]["note"] for m in s._graded() if m.main == id and m.id in s.state["debates"]]
            led.append({"id": id, "matches": n, "reactions": round(100 * value), "note": round(sum(notes) / len(notes)) if notes else None})
        return {"dossier": round(now), "blind": True, "matches": shown, "judged": s.judged(matches), "main": s.main()["id"], "eligible": s.eligible(), "configurations": L, "led": led,
                "signals": [{"name": n, "label": labels[n], "effect": "up" if u else "down", "start": s.importances[n]} for n, u in zip(s.names, s.up)]}

    def judged(s, matches):
        """The turns Claude has judged in these matches, with the signals of every candidate: to compare the network and the formula on real choices.
        blind: he had not seen what follows. A turn may be there twice, once of each kind."""
        out = []
        for id, verdicts, blind in [(id, v, k == "blind") for k in ("verdicts", "blind") for id, v in s.state[k].items()]:
            m = s.matches.get(id) if id in matches else None
            for i, name in sorted(verdicts.items(), key=lambda x: int(x[0])) if m else ():
                if int(i) < len(m.turns):
                    t = m.turns[int(i)]
                    out.append({"match": id, "turn": int(i), "blind": blind, "choice": None if name == jury.NOBODY else name, "asked": None if t["actual"] is None else m.names.get(t["actual"], "?"),
                                "players": [m.names.get(p, "?") for p in t["players"]], "S": [round(float(x), 3) for x in t["S"]], "X": [[round(float(v), 3) for v in x] for x in t["X"]]})
        return out

    def learn(s):
        """A network corrects the formula after the blind verdicts. Awaike keeps it only if it does better on matches it has not seen.
        -> (its weights or None, what to tell)"""
        c = s.network.learner()
        A = [s.importances[n] for n in s.names]
        for id, verdicts in s.state["blind"].items():
            m = s.matches.get(id)
            for i, name in verdicts.items() if m else ():
                t = m.turns[int(i)] if int(i) < len(m.turns) else {"players": []}
                names = [m.names.get(p, "?") for p in t["players"]]
                if name in names or (names and name == jury.NOBODY):
                    c.choisir(t["X"], [A] * len(names), t["S"], None if name == jury.NOBODY else names.index(name), id)
        r = c.apprendre()
        k = r.get("controle")
        if not k:
            return None, ""
        net = {k: v.tolist() for k, v in c.reseau.p.items()} if r["appris"] else None
        if net and not s.sane({"engine": "learned", "net": net, "sensitivity": 0, "importances": s.importances}):
            return None, "Le réseau entraîné réagit mal aux cas simples : il n'est pas gardé."
        return (net,
                f"Réseau entraîné sur {k['exemples']} choix à l'aveugle : {100 * k['entraine']:.0f} % de bons choix sur des parties jamais vues, contre {100 * k['depart']:.0f} % pour la formule. " + ("Il entre en lice." if r["appris"] else "Pas assez sûr : il n'est pas gardé."))

    def apply(s, o, now):
        """Claude decides, within limits: half may leave, the main one must have been tried, and worse debates undo it."""
        s.state["jury"], s.state["fresh"] = {"dossier": o["dossier"], "t": round(now), "why": o["why"]}, 0
        for id, name in o["moments"].items():
            match, _, turn = id.rpartition(":")
            if match in s.matches and turn.isdigit():
                if o["blind"]:
                    s.state["blind"].setdefault(match, {}).setdefault(turn, name)        # a blind verdict never changes
                else:
                    s.state["verdicts"].setdefault(match, {})[turn] = name
        s.state["debates"].update({k: v for k, v in o["debates"].items() if k in s.matches})
        text = s._rollback()
        if not text and o["main"] != s.main()["id"] and o["main"] in s.eligible():
            before, g = s.main(), s.get(o["main"])
            s.state["mains"], s.state["main"] = [before["id"]], g["id"]
            text = f"{g['name']} devient la principale, à la place de {before['name']}."
        net, learned = s.learn()
        text = " ".join(x for x in (text or f"{s.main()['name']} reste la principale.", o["why"], learned) if x)
        notes = {g["id"]: s.grade(g)["grade"] for g in s.state["population"]}
        out = sorted((g for g in s.state["population"] if g["id"] not in o["keep"] and not s._safe(g)), key=lambda g: notes[g["id"]])[:SIZE // 2]
        parents = {g["id"]: g for g in s.state["population"]}
        if net:                                          # takes the place of the one before it, else of the worst
            others = sorted((g for g in s.state["population"] if g not in out and not s._safe(g)), key=lambda g: (g["engine"] != "learned", notes[g["id"]]))
            out += [g for i, g in enumerate(others) if g["engine"] == "learned" or (i == 0 and not out)]
        s._remove(out)
        new = []
        if net:
            g = s._born(f"Apprise N° {s.state['next']}", "learned", {}, 0, "apprentissage")
            g.update(net=net, signals=s.names)
            new.append(g)
        for c in o["children"]:
            p = parents.get(c["parent"])
            if p and len(s.state["population"]) < SIZE:
                genes = {**p["importances"], **c["importances"]}
                if s.sane({"engine": c["engine"], "sensitivity": c["sensitivity"], "importances": genes}):
                    g = s._born(None, c["engine"], genes, c["sensitivity"], "Claude", [p["id"]])
                    g["why"] = c["why"]
                    new.append(g)
        s._tell(now, "claude", None, [(g, notes[g["id"]]) for g in out], new + s._refill(), text)
        s._save()
        s.prune()

    # ----- the sorts -----
    def tick(s, now=None):
        """Called every minute. Nothing moves while a match is being played."""
        now = now or time.time()
        if not s.on or any(now - m.last < IDLE for m in s.matches.values()):
            return
        for m in sorted(s._graded(), key=lambda m: m.start):
            if m.id not in s.state["sorted"]:
                s.after_match(m, now)
        for id in sorted(s.matches, key=lambda i: s.matches[i].start)[:-WINDOW]:
            del s.matches[id]
        s.cache = {k: v for k, v in s.cache.items() if k[1] in s.matches and s.get(k[0])}
        if s.received and s.received["dossier"] > s.state["jury"]["dossier"]:
            s.apply(s.received, now)
        if now - s.state["jury"]["t"] < JURY_SILENCE:
            return
        day, hour = time.strftime("%Y-%m-%d", time.gmtime(now)), time.gmtime(now).tm_hour
        if hour >= DAILY_HOUR and s.state["day"] != day and s.state["fresh"] >= DAILY_MATCHES:
            s.state["day"] = day
            s.every_day(now)

    def _tell(s, now, kind, match=None, out=(), new=(), text=""):
        s.state["journal"].append({"t": round(now), "kind": kind, "match": match, "out": [[g["name"], x] for g, x in out], "new": [g["name"] for g in new], "text": text})

    def _remove(s, L):
        ids = {g["id"] for g in L}
        s.state["population"] = [g for g in s.state["population"] if g["id"] not in ids]

    def _safe(s, g):
        """The starting one, the main one and the one before it, to go back to."""
        return g["id"] in (0, s.state["main"], *s.state["mains"])

    def after_match(s, m, now):
        """The small sort: the configurations far behind on this match leave."""
        s.state["sorted"].append(m.id)
        s.state["fresh"] += 1
        notes = {g["id"]: s.grade(g, [m])["grade"] for g in s.state["population"]}
        median = float(np.median(list(notes.values())))
        bad = sorted((g for g in s.state["population"] if not s._safe(g) and notes[g["id"]] < median - BAD), key=lambda g: notes[g["id"]])[:BAD_MAX]
        s._remove(bad)
        s._tell(now, "partie", m.id, [(g, notes[g["id"]]) for g in bad], s._refill(), f"médiane {median:.0f}")
        s._save()

    def every_day(s, now):
        """The big sort: choose the main configuration, then keep the best half."""
        s.state["fresh"], text = 0, s._choose_main(now)
        rank = sorted(s.state["population"], key=lambda g: -s.grade(g)["grade"])
        notes = {g["id"]: s.grade(g)["grade"] for g in rank}
        out = [g for g in rank[SIZE // 2:] if not s._safe(g)]
        s._remove(out)
        s._tell(now, "jour", None, [(g, notes[g["id"]]) for g in out], s._refill(), text)
        s._save()
        s.prune()

    def _rollback(s):
        main = s.main()
        value, n = s.real(main["id"])
        before = s.get(s.state["mains"][-1]) if s.state["mains"] else None
        if before and n >= PROOF:
            old, k = s.real(before["id"])
            if k >= PROOF and value < old - FALL:
                s.state["banned"].append(main["id"])
                s.state["main"] = s.state["mains"].pop()
                return f"{main['name']} quitte le service : ses débats font moins réagir ({value:.2f} contre {old:.2f}). Retour à {before['name']}."

    def _choose_main(s, now):
        back, main, best = s._rollback(), s.main(), None
        if back:
            return back
        for g in s.state["population"]:
            # Only matches played after its birth: it was bred from the others.
            M = [m for m in s._graded() if m.start > g["born"]]
            if g["id"] == main["id"] or g["id"] in s.state["banned"] or len(M) < PROOF:
                continue
            a, b = s.grade(g, M), s.grade(main, M)
            gain, wins = a["grade"] - b["grade"], sum(a["each"][k] > b["each"][k] for k in a["each"])
            if gain >= MARGIN and wins >= 2 / 3 * len(M) and (not best or gain > best[0]):
                best = gain, g, wins, len(M)
        if not best:
            return f"{main['name']} reste la principale."
        gain, g, wins, n = best
        s.state["mains"] = [*s.state["mains"], main["id"]][-1:]
        s.state["main"] = g["id"]
        return f"{g['name']} devient la principale : {gain:.0f} points de plus que {main['name']}, meilleure dans {wins} parties sur {n}."

    # ----- the page -----
    def read(s, labels):
        M = sorted(s._graded(), key=lambda m: -m.start)
        P, eligible = [], s.eligible()
        for g in s.state["population"]:
            r = s.grade(g)
            changes = sorted(((n, g["importances"][n], a) for n, a in s.importances.items() if abs(g["importances"][n] - a) >= 0.05), key=lambda x: -abs(x[1] - x[2]))
            P.append({**{k: g[k] for k in ("id", "name", "engine", "sensitivity", "origin", "parents", "born")}, "grade": r["grade"], "parts": r["parts"], "rules": round(float(np.dot(r["parts"], WEIGHTS)), 1), "agreement": None if (a := s.agreement(g, M)) is None else round(100 * a), "why": g.get("why", ""), "main": g["id"] == s.main()["id"], "tests": (tests := sum(m.start > g["born"] for m in M)),
                      "eligible": g["id"] in eligible, "missing": 0 if g["id"] in eligible else max(0, JURY_PROOF - tests),
                      "changes": [[labels[n], x, a] for n, x, a in changes]})
        # Claude chooses the main one by how often it agrees with him: that order first, the grade when he has not judged yet.
        P.sort(key=lambda x: (-1 if x["agreement"] is None else x["agreement"], x["grade"]), reverse=True)
        main, rival = s.main(), next((x for x in P if not x["main"]), None)
        rows = []
        for m in M:
            impacts = [t["impact"] for t in m.turns if t["impact"] is not None]
            r = {"match": m.id, "start": m.start, "main": m.main, "turns": len(m.turns), "impact": round(100 * float(np.mean(impacts))), "passes": sum(t["impact"] == 0 for t in m.turns), "opinion": s.state["debates"].get(m.id), "differences": []}
            if rival:
                g = s.get(rival["id"])
                name = lambda t, i: None if i is None else m.names.get(t["players"][i], "?")
                for t, i in zip(m.turns, s.choices(g, m)):
                    if t["actual"] is not None and (i is None or t["players"][i] != t["actual"]):
                        r["differences"].append([t["sec"], m.names.get(t["actual"], "?"), name(t, i)])
            rows.append(r)
        return {"on": s.on, "kept": bool(s.folder), "main": main["name"], "rival": rival and rival["name"], "population": P, "matches": rows,
                "names": {g["id"]: g["name"] for g in s.state["population"]}, "journal": s.state["journal"][::-1], "fresh": s.state["fresh"], "needed": DAILY_MATCHES, "hour": DAILY_HOUR, "jury": s.state["jury"]}

    def prune(s):
        """Old matches leave the disk."""
        if s.folder:
            folder = os.path.join(s.folder, "parties")
            for f in sorted((f for f in os.listdir(folder) if f.endswith(".jsonl")), key=lambda f: os.path.getmtime(os.path.join(folder, f)))[:-KEPT]:
                os.remove(os.path.join(folder, f))
