"""python test_veilleur.py path/to/Awaike: checks that the network behaves with the real signals."""
import json, sys, tempfile, time

import numpy as np

import evolution, veilleur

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
print("OK")
