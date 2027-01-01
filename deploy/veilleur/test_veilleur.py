"""python test_veilleur.py path/to/Awaike: checks that the network behaves with the real signals."""
import json, sys, tempfile, time

import numpy as np

import evolution, jury, veilleur

with open(veilleur.SIGNALS, encoding="utf-8") as f:
    signals = json.load(f)
start = time.time()
service = veilleur.Service(sys.argv[1], signals)
print(f"trained in {time.time() - start:.0f} s")
names = [s["name"] for s in signals]
AMBIENT = {"werewolves_left": 1, "special_roles_left": 1, "not_spoken_today": 1, "nobody_died": 1}


def urge(sensitivity=0.5, **values):
    v = {**AMBIENT, **values}
    assert set(v) <= set(names), set(v) - set(names)
    return service.urges({"signals": [{"name": s["name"], "effect": s["effect"]} for s in signals], "importances": [s["importance"] for s in signals],
                          "players": [{"sensitivity": sensitivity, "values": [v.get(n, 0) for n in names]}]})["urges"][0]


cases = [("at rest", urge(), False), ("accused", urge(accused=1), True), ("questioned", urge(questioned=1), True),
         ("just got an answer", urge(answered=1, not_spoken_today=0, no_urge=0.2), True),
         ("only mentioned", urge(mentioned=1), False), ("long silence", urge(silent_time=1, silent_messages=1), True),
         ("short silence", urge(silent_time=0.2, silent_messages=0.3), False), ("seer who found a werewolf", urge(secret=1), True),
         ("accused but just spoke", urge(accused=0.6, just_spoke=1, not_spoken_today=0), False),
         ("talkative, mentioned and curious", urge(0.7, mentioned=1, topic=0.8), True), ("quiet, same", urge(0.3, mentioned=1, topic=0.5), False)]
for name, value, expected in cases:
    print(f"{value:.2f}  {name}")
assert all((v > 0.5) == e for _, v, e in cases), "unexpected answer"
for bad in ({}, {"signals": []}):
    try:
        service.urges(bad)
        raise AssertionError("accepted")
    except veilleur.BadRequest:
        pass

# Evolution: what a match says about each configuration, the two sorts, and the choice of the main one.
X = np.array([[AMBIENT.get(n, 0) for n in names]] * 3, float)
X[1, names.index("questioned")] = 1
seats = [{"player": p, "name": n, "alive": True} for p, n in enumerate("ABCD")]


def play(e, id, passes=False, rounds=6):
    """B is questioned, speaks or passes, then C answers B."""
    events = []
    for _ in range(rounds):
        e.follow(id, {"seconds": 5, "seats": seats, "events": events}, [0, 1, 2], X, np.full(3, 0.5))
        events = events + ([{"kind": "pass", "actor": 1}] if passes else [{"kind": "message", "actor": 1, "mentions": []}, {"kind": "message", "actor": 2, "mentions": [{"player": 1, "tone": "question"}]}])
    e.follow(id, {"seconds": 9, "seats": seats, "events": events}, [0, 1, 2], X, np.full(3, 0.5))


with tempfile.TemporaryDirectory() as folder:
    seeds = evolution.load_seeds(veilleur.os.path.join(veilleur.HERE, "variants.json"), names)
    make = lambda: evolution.Evolution(service.network, signals, seeds, folder)
    e = make()
    assert len(e.state["population"]) == evolution.SIZE and all(e.sane(g) for g in e.state["population"]) and e.main()["id"] == 0
    assert (e.urges(e.get(0), X, np.full(3, 0.5)) == service.network.envies(X, np.tile([s["importance"] for s in signals], (3, 1)), np.full(3, 0.5))).all()
    play(e, "prd-1")
    play(e, "prd-pass", passes=True)
    play(e, "uat-1")
    assert set(e.matches) == {"prd-1", "prd-pass"}
    assert [t["impact"] for t in e.matches["prd-1"].turns] == [1.0] * 6 + [None] and [t["impact"] for t in e.matches["prd-pass"].turns] == [0.0] * 6 + [None]
    before = e.grade(e.get(0))
    e = make()                                          # a restart loses nothing
    assert e.grade(e.get(0)) == before and [t["said"] for t in e.matches["prd-1"].turns][1] == [0, 1, 1]

    mute = e._born("mute", "network", {}, -0.4, "test")
    mute["importances"].update(questioned=0.05, accused=0.05)
    now = time.time()
    e.tick(now)
    assert mute in e.state["population"] and not e.state["sorted"], "nothing moves while a match is played"
    e.tick(now + evolution.IDLE + 60)
    assert mute not in e.state["population"] and set(e.state["sorted"]) == {"prd-1", "prd-pass"} and len(e.state["population"]) == evolution.SIZE

    # A better one, proven on matches played after its birth, becomes the main one; then its real debates get worse.
    e._remove([next(g for g in e.state["population"] if not e._safe(g))])
    good, grade = e._refill()[0], e.grade
    e.grade = lambda g, M=None: {"grade": 90 if g is good else 50, "parts": [0, 0, 0], "each": {m.id: 90 if g is good else 50 for m in M or e._graded()}}
    midnight = now - now % 86400 + 86400 * 2 + evolution.DAILY_HOUR * 3600
    play(e, "prd-2")
    e.tick(midnight)
    assert e.main() is e.get(0), "one match proves nothing"
    for i in range(3, 7):
        play(e, f"prd-{i}")
    e.tick(midnight + 86400)
    assert e.main()["id"] == good["id"] and len(e.state["population"]) == evolution.SIZE and e.get(0), e.state["journal"][-1]
    e.grade = grade
    for i in range(5):
        play(e, f"prd-worse{i}", passes=True)
    assert e.matches["prd-worse0"].main == good["id"]
    for i in range(1, 4):
        play(e, f"prd-ok{i}")                           # led by the new one too, but let the first one have led them
        e.matches[f"prd-ok{i}"].main = 0
    e.tick(midnight + 2 * 86400)
    assert e.main()["id"] == 0 and good["id"] in e.state["banned"], e.state["journal"][-1]
    assert make().state == json.loads(json.dumps(e.state)) and json.dumps(e.read({n: n for n in names}))

# The opinion of Claude: what he reads, and what he may decide.
with tempfile.TemporaryDirectory() as folder:
    e = evolution.Evolution(service.network, signals, seeds, folder)
    mute = e.state["population"][3]
    mute.update(sensitivity=-0.4, engine="network")
    mute["importances"].update(questioned=0.05, accused=0.05)
    for i in range(3):
        play(e, f"prd-{i}")
    late = time.time
    evolution.time.time = lambda: late() + evolution.IDLE + 60
    try:
        labels = {n: n for n in names}
        assert not e.dossier({"prd-9"}, labels)["matches"], "a match not aired yet is never shown"
        d = json.loads(json.dumps(e.dossier({"prd-0", "prd-1"}, labels)))
        assert [m["match"] for m in d["matches"]] == ["prd-0", "prd-1"]
        moment = d["matches"][0]["moments"][0]
        assert set(moment["options"]) == {"B", "personne"} and not {"population", "configurations"} & set(d["matches"][0]), moment
        opinion = {"dossier": d["dossier"], "moments": {x["id"]: "B" for m in d["matches"] for x in m["moments"]}, "debates": {m["match"]: {"note": 70, "comment": "Vif."} for m in d["matches"]},
                   "keep": [c["id"] for c in d["configurations"] if c["id"] not in (mute["id"], 7)], "main": 5, "children": [{"parent": 5, "engine": "formula", "sensitivity": 0, "importances": {"silent_time": 0.7}, "why": "essai"}], "why": "Raison."}
        assert 5 in d["eligible"]
        for bad in ({**opinion, "keep": []}, {**opinion, "main": "x"}, {**opinion, "children": [{"parent": 5, "engine": "network", "importances": {"rm": 1}}]}, {**opinion, "debates": {"prd-0": {"note": 900}}}, [], {**opinion, "dossier": True}):
            try:
                jury.read(bad, names)
                raise SystemExit(f"accepted: {bad}")
            except ValueError:
                pass
        e.received = jury.read(opinion, names)
        e.tick(late() + evolution.IDLE + 60)
        j = e.state["journal"][-1]
        assert j["kind"] == "claude" and e.main()["id"] == 5 and not e.get(mute["id"]) and e.get(0) and len(e.state["population"]) == evolution.SIZE, j
        child = next(g for g in e.state["population"] if g["origin"] == "Claude")
        assert child["importances"]["silent_time"] == 0.7 and child["engine"] == "formula" and child["parents"] == [5]
        assert e.agreement(e.main(), list(e.matches.values())) == 1 and not e.dossier({"prd-0", "prd-1"}, labels)["matches"], "judged once"
        done = json.loads(json.dumps(e.dossier({"prd-0"}, labels)))["judged"]
        assert done and {x["match"] for x in done} == {"prd-0"} and all(x["choice"] == "B" and len(x["X"]) == len(x["players"]) == len(x["S"]) and len(x["X"][0]) == len(names) for x in done), "signals of the judged turns, aired matches only"
        assert not e.dossier({"prd-9"}, labels)["judged"]
        P = e.read(labels)["population"]
        assert [x["agreement"] for x in P] == sorted((x["agreement"] for x in P), reverse=True) and {x["id"]: (x["eligible"], x["missing"]) for x in P}[child["id"]] == (False, evolution.JURY_PROOF)
        n = len(e.state["journal"])
        e.tick(late() + evolution.IDLE + 90)
        assert len(e.state["journal"]) == n, "an opinion is applied once"
        # It cannot empty the population, nor name a main one never tried.
        e.received = jury.read({**opinion, "dossier": d["dossier"] + 1, "keep": [0], "main": e.state["population"][-1]["id"], "children": []}, names)
        old = {g["id"] for g in e.state["population"]}
        e.tick(late() + evolution.IDLE + 120)
        assert e.main()["id"] == 5 and len(old & {g["id"] for g in e.state["population"]}) == evolution.SIZE // 2
    finally:
        evolution.time.time = late

# A match recorded before the texts were kept: still offered, and linked to what the arena recorded.
with tempfile.TemporaryDirectory() as folder:
    e = evolution.Evolution(service.network, signals, seeds, folder)
    play(e, "prd-old")
    path = veilleur.os.path.join(folder, "parties", "prd-old.jsonl")
    with open(path, encoding="utf-8") as f:
        rows = [json.loads(x) for x in f]
    for x in rows[1:]:
        x["events"] = [v[:3] for v in x["events"]]
        x["t"] -= 2 * evolution.IDLE
    with open(path, "w", encoding="utf-8") as f:
        f.writelines(json.dumps(x) + "\n" for x in rows)
    [m] = evolution.Evolution(service.network, signals, seeds, folder).dossier({"prd-old"}, {n: n for n in names})["matches"]
    assert m["events"][0] == ["message", "B", None, ""], m["events"][0]
    event = lambda i, type, **k: {"event": {"sequence": i, "type": type, "visibility": "Public", **k}}
    arena = {"seats": [{"seat": p, "name": n} for p, n in enumerate("ABCD")], "items": [event(0, "day_started")] + [event(i + 1, "speech", actor=1 + i % 2, text=f"message {i}") for i in range(12)] + [event(20, "game_ended")]}
    turn = next(x for x in m["turns"] if x["common"] == "B")
    assert set(turn["options"]) == {"A", "B", "C", "personne"}, turn
    best = e.state["population"][5]
    e.state["verdicts"]["prd-old"] = {turn["id"].rpartition(":")[2]: "A"}        # all wrong together
    assert {e.agreement(g, [e.matches["prd-old"]]) for g in e.state["population"]} == {0}
    best["importances"].update(questioned=0.05)
    e.cache.clear()
    e.state["verdicts"]["prd-old"] = {turn["id"].rpartition(":")[2]: "personne"}
    assert e.agreement(best, [e.matches["prd-old"]]) == 1 and e.agreement(e.get(0), [e.matches["prd-old"]]) == 0, "correcting a common mistake pays"
    lines = jury.link(m, arena)
    assert lines[0] == (None, "[day_started]") and lines[1] == (0, "B: message 0") and len(lines) == 13, lines
    arena["items"][3]["event"]["actor"] = 0
    assert jury.link(m, arena) is None, "another match is never mixed in"
print("OK")
