"""The daily opinion of Claude on the debates (JURY.md). The standard library is enough.

python jury.py debats  FILE             the debates to judge, without saying which configuration chose whom
python jury.py bilan   FILE OPINION     what these verdicts say about each configuration
python jury.py verifie FILE OPINION     what the service would refuse

FILE comes from the site (/api/veilleur/debats), OPINION is written by Claude. The service checks the opinion with
read() too: whatever it says, it can only name configurations, move importances and give notes."""
import json, sys

NOBODY = "personne"


def text(x, size):
    return " ".join(str(x or "").split())[:size]


def number(x, low, high, what):
    if isinstance(x, bool) or not isinstance(x, (int, float)) or not low <= x <= high:
        raise ValueError(f"{what}: a number from {low} to {high} expected, not {x!r}")
    return x


def read(d, signals):
    """The opinion, reduced to what is known. Raises ValueError when it cannot be used."""
    if not isinstance(d, dict):
        raise ValueError("a JSON object is expected")
    group = lambda k, kind: d.get(k) if isinstance(d.get(k), kind) else kind()
    out = {"dossier": int(number(d.get("dossier"), 1, 1e11, "dossier")), "main": int(number(d.get("main"), 0, 1e9, "main")), "why": text(d.get("why"), 600),
           "keep": [int(number(x, 0, 1e9, "keep")) for x in group("keep", list)][:100],
           "moments": {text(k, 80): text(v, 40) for k, v in list(group("moments", dict).items())[:500] if v},
           "debates": {}, "children": []}
    if not out["keep"]:
        raise ValueError("keep: at least one configuration expected")
    for k, v in list(group("debates", dict).items())[:50]:
        if not isinstance(v, dict):
            raise ValueError(f"debates {k!r}: an object expected")
        out["debates"][text(k, 60)] = {"note": number(v.get("note"), 0, 100, f"note of {k}"), "comment": text(v.get("comment"), 400)}
    for c in group("children", list)[:20]:
        if not isinstance(c, dict) or c.get("engine") not in ("network", "formula") or not isinstance(c.get("importances", {}), dict):
            raise ValueError("children: engine (network or formula) and importances expected")
        unknown = set(c.get("importances", {})) - set(signals)
        if unknown:
            raise ValueError(f"children: unknown signals {sorted(unknown)}")
        out["children"].append({"parent": int(number(c.get("parent"), 0, 1e9, "parent")), "engine": c["engine"], "sensitivity": number(c.get("sensitivity", 0), -0.4, 0.4, "sensitivity"),
                                "importances": {k: number(v, 0.05, 1, k) for k, v in c.get("importances", {}).items()}, "why": text(c.get("why"), 200)})
    return out


def clock(s):
    return f"{int(s) // 60}:{int(s) % 60:02d}"


def debates(d):
    print(f"dossier {d['dossier']}. {len(d['matches'])} matches to judge.\n")
    for m in d["matches"]:
        print(f"=== MATCH {m['match']} ({len(m['moments'])} moments)")
        at = {}
        for x in m["moments"]:
            at.setdefault(x["after"], []).append(x)
        for i, (kind, who, whom, said) in enumerate(m["events"] + [["end", None, None, ""]]):
            for x in at.get(i, []):
                print(f"  >>> MOMENT {x['id']} (debate at {clock(x['sec'])}): who should speak now? {' | '.join(x['options'])}")
            if kind == "message":
                print(f"{who}: {said}")
            elif kind != "end":
                print(f"[{who} " + {"pass": "does not want to speak", "vote": f"votes against {whom}", "out": "is out of the game"}.get(kind, kind) + "]")
        print()


def results(d, opinion):
    verdicts = opinion.get("moments", {})
    print(f"Main: {d['main']}. Alive: {len(d['configurations'])}. {len(verdicts)} verdicts. The signals and the starting values are in the file (signals).\n")
    for c in d["configurations"]:
        known = [k for k in verdicts if k in c["choices"]]
        same = sum(c["choices"][k] == verdicts[k] for k in known)
        print(f"{c['id']:>4} {c['name']}{' MAIN' if c['main'] else ''} | agrees with you {same}/{len(known)} | rules {c['rules']} | parts (reactions, answers, balance) {c['parts']} | opinions before {c['agreement']} | matches since birth {c['tests']} | {c['engine']} {c['sensitivity']:+} | from {c['parents']}")
        print("       " + (", ".join(f"{n} {a}->{x}" for n, x, a in c["changes"][:12]) or "starting values"))
    print("\nMatches led by each main one (your notes, share of reactions):")
    for l in d["led"]:
        print("  ", l)
    print("Eligible as main:", d["eligible"])


def main():
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    with open(sys.argv[2], encoding="utf-8") as f:
        d = json.load(f)
    if sys.argv[1] == "debats":
        return debates(d)
    with open(sys.argv[3], encoding="utf-8") as f:
        opinion = json.load(f)
    if sys.argv[1] == "bilan":
        return results(d, opinion)
    o = read(opinion, [x["name"] for x in d["signals"]])
    alive, moments = {c["id"] for c in d["configurations"]}, {x["id"]: x["options"] for m in d["matches"] for x in m["moments"]}
    wrong = [f"unknown configuration {i}" for i in {*o["keep"], o["main"], *(c["parent"] for c in o["children"])} - alive]
    wrong += [f"moment {k}: {v!r} is not one of {moments.get(k)}" for k, v in o["moments"].items() if v not in moments.get(k, [])]
    wrong += [f"no verdict for {k}" for k in moments if k not in o["moments"]] + [f"no note for {m['match']}" for m in d["matches"] if m["match"] not in o["debates"]]
    wrong += [f"{o['main']} cannot be the main one yet"] * (o["main"] not in d["eligible"]) + ["wrong dossier"] * (o["dossier"] != d["dossier"])
    wrong += [f"{len(alive) - len(alive & set(o['keep']))} leave: 6 at most"] * (len(alive - set(o["keep"])) > 6)
    print("\n".join(wrong) or "OK")
    sys.exit(bool(wrong))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
