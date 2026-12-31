"""The daily opinion of Claude on the debates (JURY.md). The standard library is enough.

python jury.py debats  FILE             the debates to judge, without saying which configuration chose whom
python jury.py bilan   FILE OPINION     what these verdicts say about each configuration
python jury.py verifie FILE OPINION     what the service would refuse

FILE comes from the site (/api/veilleur/debats), with the matches of the arena beside it (matches/<id>.json, from
/api/matches/<id>/timeline): link() puts the two together. OPINION is written by Claude. The service checks the opinion with
read() too: whatever it says, it can only name configurations, move importances and give notes."""
import json, os, sys

NOBODY = "personne"
MISTAKES = 5        # common mistakes Claude may point out in a match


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


# What the Veilleur calls the events of the arena, and who they are about.
KINDS = {"speech": ("message", "actor"), "vote_cast": ("vote", "actor"), "player_killed": ("out", "target"), "player_eliminated": ("out", "target")}
HIDDEN = {"game_started", "role_assigned", "discussion_ended", "message_interrupted", "game_ended"}


def link(m, t):
    """The turns noted by the Veilleur, inside the whole match recorded by the arena: texts, roles, nights, votes.
    -> [(number of the event for the Veilleur or None, line)], or None when the two do not tell the same match"""
    names = {x["seat"]: x["name"] for x in t["seats"]}
    events = iter(sorted((i["event"] for i in t["items"] if i.get("event")), key=lambda e: e["sequence"]))

    def line(e):
        who, whom = names.get(e.get("actor")), names.get(e.get("target"))
        if e["type"] == "speech":
            return f"{who}: {text(e.get('text'), 1000)}"
        parts = [e["type"], who, whom and f"-> {whom}", e.get("text") and f"\"{text(e['text'], 1000)}\"", " ".join(f"{k}={v}" for k, v in (e.get("data") or {}).items())]
        return ("[" if e["visibility"] == "Public" else "[secret: ") + " ".join(p for p in parts if p) + "]"

    out = []
    for n, (kind, who, _, _) in enumerate(m["events"]):
        if kind == "pass":
            out.append((n, f"[{who} does not want to speak]"))
            continue
        for e in events:
            if e["type"] in KINDS:
                if KINDS[e["type"]][0] != kind or names.get(e.get(KINDS[e["type"]][1])) != who:
                    return None
                out.append((n, line(e)))
                break
            if e["type"] not in HIDDEN:
                out.append((None, line(e)))
        else:
            return None
    return out + [(None, line(e)) for e in events if e["type"] not in HIDDEN]


def load(path):
    """The debates, linked to the matches of the arena when they are beside FILE (matches/<id>.json)."""
    with open(path, encoding="utf-8") as f:
        d = json.load(f)
    kept = []
    for m in d["matches"]:
        file = os.path.join(os.path.dirname(os.path.abspath(path)), "matches", m["match"].split("-")[-1] + ".json")
        m["lines"] = None
        if os.path.exists(file):
            with open(file, encoding="utf-8") as f:
                m["arena"] = json.load(f)
            m["lines"] = link(m, m["arena"])
        if m["lines"] is None and any(e[0] == "message" and e[3] for e in m["events"]):
            m["lines"] = [(n, f"{who}: {said}" if kind == "message" else f"[{kind} {who}{' -> ' + whom if whom else ''}]") for n, (kind, who, whom, said) in enumerate(m["events"])]
        if m["lines"] is None:
            print(f"(match {m['match']} left out: its texts were not found)", file=sys.stderr)
        else:
            kept.append(m)
    d["matches"] = kept
    return d


def debates(d):
    print(f"dossier {d['dossier']}. {len(d['matches'])} matches to judge.\n")
    for m in d["matches"]:
        print(f"=== MATCH {m['match']} ({len(m['moments'])} moments)")
        if "arena" in m:
            print("Players: " + ", ".join(f"{x['seat']} {x['name']} ({x.get('role')}, {x.get('personality')})" for x in m["arena"]["seats"]))
        at = {}
        for x in m["moments"]:
            at.setdefault(x["after"], []).append(x)
        turns = {x["after"]: x["id"].rpartition(":")[2] for x in m.get("turns", [])}
        for n, line in m["lines"]:
            for x in at.pop(n, []):
                print(f"  >>> MOMENT {x['id']} (at {clock(x['sec'])}): who should speak now? {' | '.join(x['options'])}")
            print(line + (f"   (turn {turns[n]})" if n in turns else ""))
        print()


def results(d, opinion):
    verdicts = opinion.get("moments", {})
    print(f"Main: {d['main']}. Alive: {len(d['configurations'])}. {len(verdicts)} verdicts. The signals and the starting values are in the file (signals).\n")
    common = {x["id"]: x["common"] for m in d["matches"] for x in m.get("turns", [])}
    wrong = {k: v for k, v in verdicts.items() if k in common and common[k] != v}
    print(f"Common mistakes you point out: {len(wrong)}. A new configuration that corrects them will gain on the others.")
    for k, v in wrong.items():
        print(f"   {k}: all asked {common[k]}, you say {v}")
    for k in (k for k in verdicts if common.get(k) == verdicts[k]):
        print(f"   {k}: they all asked {common[k]} as you do, this is not a mistake")
    print()
    for c in d["configurations"]:
        choices = {**common, **c["choices"]}
        known = [k for k in verdicts if k in choices]
        same = sum(choices[k] == verdicts[k] for k in known)
        print(f"{c['id']:>4} {c['name']}{' MAIN' if c['main'] else ''} | agrees with you {same}/{len(known)} | rules {c['rules']} | parts (reactions, answers, balance) {c['parts']} | opinions before {c['agreement']} | matches since birth {c['tests']} | {c['engine']} {c['sensitivity']:+} | from {c['parents']}")
        print("       " + (", ".join(f"{n} {a}->{x}" for n, x, a in c["changes"][:12]) or "starting values"))
    print("\nHow these matches ended:")
    for m in d["matches"]:
        if "arena" in m:
            print(f"   {m['match']}: {m['arena'].get('outcome')} wins ({m['arena'].get('reason')}) | your note {opinion.get('debates', {}).get(m['match'], {}).get('note')}")
    print("\nMatches led by each main one (your notes, share of reactions):")
    for l in d["led"]:
        print("  ", l)
    print("Eligible as main:", d["eligible"])


def main():
    if len(sys.argv) < 3:
        raise SystemExit(__doc__)
    d = load(sys.argv[2])
    if sys.argv[1] == "debats":
        return debates(d)
    with open(sys.argv[3], encoding="utf-8") as f:
        opinion = json.load(f)
    if sys.argv[1] == "bilan":
        return results(d, opinion)
    o = read(opinion, [x["name"] for x in d["signals"]])
    alive, moments = {c["id"] for c in d["configurations"]}, {x["id"]: x["options"] for m in d["matches"] for x in m["moments"]}
    turns = {x["id"]: x["options"] for m in d["matches"] for x in m.get("turns", [])}
    wrong = [f"unknown configuration {i}" for i in {*o["keep"], o["main"], *(c["parent"] for c in o["children"])} - alive]
    wrong += [f"moment {k}: {v!r} is not one of {moments.get(k) or turns.get(k)}" for k, v in o["moments"].items() if v not in (moments.get(k) or turns.get(k, []))]
    wrong += [f"more than {MISTAKES} common mistakes in {m['match']}" for m in d["matches"] if sum(x["id"] in o["moments"] for x in m.get("turns", [])) > MISTAKES]
    wrong += [f"no verdict for {k}" for k in moments if k not in o["moments"]] + [f"no note for {m['match']}" for m in d["matches"] if m["match"] not in o["debates"]]
    wrong += [f"{o['main']} cannot be the main one yet"] * (o["main"] not in d["eligible"]) + ["wrong dossier"] * (o["dossier"] != d["dossier"])
    wrong += [f"{len(alive) - len(alive & set(o['keep']))} leave: 6 at most"] * (len(alive - set(o["keep"])) > 6)
    print("\n".join(wrong) or "OK")
    sys.exit(bool(wrong))


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf-8")
    main()
