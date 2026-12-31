"""Other settings tried on the same debates: at each turn, each variant says who it would have asked. Only the
settings in service give the floor. The results are kept by match, with the settings used, to compare them later.

What a variant shows is a choice, not a debate: after another choice, the debate would have gone another way."""
import hashlib, json, os, sys, time

import numpy as np

VARIANTS_MAX, KEPT, SHOWN = 5, 300, 40   # variants, matches on disk, disagreements kept by match
TIE = 0.02                                # the game draws lots between urges this close
QUIET = "not_spoken_today"


def load(path, names):
    with open(path, encoding="utf-8") as f:
        variants = json.load(f)
    if len(variants) > VARIANTS_MAX or len({v["name"] for v in variants}) != len(variants):
        raise SystemExit(f"{path}: {VARIANTS_MAX} variants at most, with different names")
    for v in variants:
        wrong = set(v) - {"name", "note", "engine", "importances", "sensitivity"} or set(v.get("importances", {})) - set(names)
        if wrong or v.get("engine") not in ("network", "formula") or not all(0.05 <= a <= 1 for a in v.get("importances", {}).values()) or not -1 <= v.get("sensitivity", 0) <= 1:
            raise SystemExit(f"{path}: variant {v['name']!r} is not valid {wrong or ''}")
    return variants


def formula(X, A, S, up):
    """What the network of Awaike was trained to imitate (_tirage in debat/moteur.py), computed exactly."""
    urge = 1 - np.prod(1 - (X * A)[:, up], 1)
    urge = urge * np.prod(1 - X[:, ~up] * np.minimum(1, 1.1 * A[:, ~up]), 1)
    return 1 / (1 + np.exp(-12 * (urge - (0.8 - 0.6 * S))))


class Comparison:
    def __init__(s, network, signals, variants, folder=None):
        s.network, s.variants, s.folder, s.matches = network, variants, folder, {}
        s.names, s.up = [x["name"] for x in signals], np.array([x["effect"] == "up" for x in signals])
        s.quiet = s.names.index(QUIET) if QUIET in s.names else None
        s.settings = {"network": network.key[:10], "importances": {x["name"]: x["importance"] for x in signals}, "variants": variants}
        s.id = hashlib.sha256(json.dumps(s.settings, sort_keys=True).encode()).hexdigest()[:8]
        if folder:
            os.makedirs(folder, exist_ok=True)
            for file in os.listdir(folder):
                if file.endswith(".json"):
                    try:
                        with open(os.path.join(folder, file), encoding="utf-8") as f:
                            m = json.load(f)
                        s.matches[m["match"], m["settings_id"]] = m
                    except (ValueError, KeyError, OSError) as e:
                        print("comparison ignored:", file, repr(e), file=sys.stderr, flush=True)

    def urges(s, v, X, A, S):
        A = A.copy()
        for name, a in v.get("importances", {}).items():
            A[:, s.names.index(name)] = a
        S = np.clip(S + v.get("sensitivity", 0), 0, 1)
        return formula(X, A, S, s.up) if v["engine"] == "formula" else s.network.envies(X, A, S)

    def follow(s, id, debate, players, X, A, S, P):
        """players: seats of the candidates; P: urges of the settings in service."""
        m = s.matches.get((id, s.id))
        if not m:
            m = s.matches[id, s.id] = {"match": id, "settings_id": s.id, "settings": s.settings, "start": round(time.time()), "seen": 0, "asked": None, "turns": 0, "given": 0, "passes": 0, "quiet": 0,
                                       "results": {v["name"]: {"same": 0, "given": 0, "quiet": 0, "passes_avoided": 0} for v in s.variants}, "differences": []}
        new, m["seen"] = debate["events"][m["seen"]:], len(debate["events"])
        # The answer to the last turn: a pass was a call for nothing.
        if m["asked"] and (e := next((e for e in new if e["kind"] in ("message", "pass")), None)) and e["kind"] == "pass" and e["actor"] == m["asked"]["player"]:
            m["passes"] += 1
            for name in m["asked"]["others"]:
                m["results"][name]["passes_avoided"] += 1

        names = {p["player"]: p["name"] for p in debate["seats"]}
        choice = lambda P: int(np.argmax(P)) if P.max() > 0.5 else None
        chosen = choice(P)
        quiet = lambda i: int(i is not None and s.quiet is not None and X[i, s.quiet] == 1)
        m["turns"] += 1
        m["given"] += chosen is not None
        m["quiet"] += quiet(chosen)
        others = {}
        for v in s.variants:
            Q, r = s.urges(v, X, A, S), m["results"][v["name"]]
            i = choice(Q)
            if i is not None and chosen is not None and Q[chosen] > 0.5 and Q[chosen] >= Q[i] - TIE:
                i = chosen
            r["given"] += i is not None
            r["quiet"] += quiet(i)
            if i == chosen:
                r["same"] += 1
            else:
                others[v["name"]] = None if i is None else names.get(players[i], "?")
        m["asked"] = None if chosen is None else {"player": players[chosen], "others": list(others)}
        if others:
            m["differences"].append({"seconds": round(debate["seconds"]), "service": None if chosen is None else names.get(players[chosen], "?"), "variants": others})
            del m["differences"][:-SHOWN]
        s.save(m)

    def save(s, m):
        # The matches of uat are played at random: they stay in memory only.
        for key in sorted((k for k in s.matches if k[0].startswith("uat-")), key=lambda k: s.matches[k]["start"])[:-20]:
            del s.matches[key]
        kept = sorted((k for k in s.matches if not k[0].startswith("uat-")), key=lambda k: s.matches[k]["start"])
        for key in kept[:-KEPT]:
            del s.matches[key]
            if s.folder and os.path.exists(s.file(key)):
                os.remove(s.file(key))
        if s.folder and not m["match"].startswith("uat-"):
            file = s.file((m["match"], m["settings_id"]))
            with open(file + ".tmp", "w", encoding="utf-8") as f:
                json.dump(m, f, ensure_ascii=False)
            os.replace(file + ".tmp", file)

    def file(s, key):
        return os.path.join(s.folder, f"{key[0]}.{key[1]}.json")

    def read(s):
        """For the page: every match, the most recent first, and the settings of today."""
        return {"id": s.id, "settings": s.settings, "kept": bool(s.folder), "matches": sorted(s.matches.values(), key=lambda m: -m["start"])}
