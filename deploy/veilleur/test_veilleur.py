"""python test_veilleur.py path/to/Awaike: checks that the network behaves with the real signals."""
import json, sys, tempfile, time

import numpy as np

import variants, veilleur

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

# Settings tried in parallel: same answers with or without them, one file a match, taken up again after a restart.
base = [AMBIENT.get(n, 0) for n in names]
speaks = [1 if n == "questioned" else v for n, v in zip(names, base)]
seats = [{"player": p, "name": n, "alive": True} for p, n in enumerate("ABC")]


def turn(service, match, events):
    return service.urges({"signals": [{"name": s["name"], "effect": s["effect"]} for s in signals], "importances": [s["importance"] for s in signals], "match": match,
                          "players": [{"player": p, "sensitivity": 0.5, "values": v} for p, v in enumerate((base, speaks, base))], "debate": {"seconds": 5, "seats": seats, "events": events}})


with tempfile.TemporaryDirectory() as folder:
    make = lambda: variants.Comparison(service.network, signals, [{"name": "same", "engine": "network"}, {"name": "nobody", "engine": "formula", "sensitivity": -0.5, "importances": {"questioned": 0.05}}], folder)
    service.comparison = make()
    asked = turn(service, "prd-1", [])["urges"]
    service.comparison = make()
    turn(service, "prd-1", [{"kind": "pass", "seconds": 6, "actor": 1}])
    turn(service, "uat-1", [])
    service.comparison = make()
    [m] = service.comparison.read()["matches"]
    assert asked[1] > 0.5 > asked[0] and (m["match"], m["turns"], m["given"], m["passes"]) == ("prd-1", 2, 2, 1), m
    assert m["results"]["same"] == {"same": 2, "given": 2, "quiet": 2, "passes_avoided": 0} and m["results"]["nobody"] == {"same": 0, "given": 0, "quiet": 0, "passes_avoided": 1}, m
    assert m["differences"][0] == {"seconds": 5, "service": "B", "variants": {"nobody": None}} and m["settings"]["importances"]["questioned"] == 0.9
print("OK")
