# Veilleur

Says which player wants to speak during the day debate of Werewolf. It runs the network of
[Awaike](https://github.com/MaelLyon/Awaike), unmodified, on the signals listed in
[`signals.json`](../../src/AiArena.Games.Werewolf/signals.json). The game computes the values, asks the player
with the strongest urge, and that player's model speaks or passes. No model is called here.

```powershell
python -m venv .venv
.venv\Scripts\pip install -r requirements.txt
.venv\Scripts\python veilleur.py --awaike C:\path\to\Awaike
```

It trains for 5 to 25 seconds (`--network FILE` keeps the result), then answers on http://127.0.0.1:8787/health. To use it:

- server: `Arena__Veilleur__Url=http://127.0.0.1:8787` and the game option `"veilleur": "true"`;
- simulator, free of charge: `--seats fake,fake,... --options veilleur=true --veilleur http://127.0.0.1:8787`.

The same address shows the dashboard of Awaike: the urge of each player, the debate and the signals. It shows the
secrets of the matches being played. Sensitivity, training and the demonstration do not work from it.

On the VPS, `docker-compose.prod.yml` runs it, reachable from the VPS only. To open the dashboard, run
`ssh -N -L 8787:127.0.0.1:8787 root@VPS`, then open http://127.0.0.1:8787 and give `ARENA_ADMIN_TOKEN`.

Beyond this machine, set `VEILLE_JETON` here and the same value in `Arena__Veilleur__Token`.

If it does not answer within 3 seconds, the rest of the debate runs on the simulated clock, and it is tried again
at the next debate. Its answers are saved with the match, so replays never need it.

To tune: change an `importance` in `signals.json` and restart both sides. To add a signal: add it to `signals.json`
and compute it in `WerewolfFloor.cs`. Then run `python test_veilleur.py path/to/Awaike`.
