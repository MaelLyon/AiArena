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

## Configurations that evolve

Twelve configurations live side by side ([`evolution.py`](evolution.py)). One is the main one: it gives the floor, the
same for a whole match. All are graded on the real debates, from 0 to 100: agree with the choices that made others react and
not with those who passed (40 %), ask players who have just been accused or questioned (30 %), ask those who have
spoken least (30 %). Every turn is kept, so a new configuration is graded on the last 30 matches at once.

- After each match (15 minutes without news): at most two configurations leave, if more than 5 points under the median.
- Once a day, Claude judges the debates blind ([`JURY.md`](JURY.md), [`jury.py`](jury.py)): each one stops at the turn to judge, he says
  who should speak, and only then sees what follows. His answer never changes, and nothing tells him who was asked nor what the configurations
  wanted. He judges up to 12 turns where they disagree and 6 drawn at random among those where they all agree. His verdicts count for
  half of the grade of these matches. He chooses who stays, the main one and the children; the service refuses what goes beyond its limits.
- An opinion without the mark `blind` is refused: its judge had an old copy of the instructions.
- The verdicts are kept with the mark `blind` (`judged` in the export). Those given before, with hindsight, are kept apart and no longer count
  once there are blind ones; these matches are offered again, the newest first, 8 at a time.
- After each opinion, a small network of Awaike learns from the blind verdicts to correct the formula by comparing the candidates. Awaike keeps it
  only if it does better, 95 times out of 100, on matches it has not seen (30 verdicts from 5 matches at least). It then joins the others as
  `Apprise N° …`, and is judged only on later matches. The decisions shown on the page say how it did.
- The exchange goes through two branches: `veilleur-debats` (workflow `veilleur-data.yml`, only matches already aired, with the signals of the
  turns he has judged, and the whole match recorded by the arena beside the turns noted here: `jury.py` links the two) and
  `claude/veilleur-avis`. `VEILLEUR_AVIS=` (empty) does without him.
- Without his opinion for 36 hours, the rules decide every night at 3:00 UTC, once 3 new matches are played: the main one is chosen, then only the best half stays. To become the
  main one, a configuration must be ahead by 3 points on the matches played since its birth, 5 at least, and better in
  two thirds of them. If the debates of a new main one get fewer reactions, the one before it comes back.
- Each one that leaves is replaced: a mix of two good ones with small changes, or, one time in three, bolder changes.

The starting configuration (`signals.json`) never leaves. [`variants.json`](variants.json) gives the others of the first day.
The page `/comparaison` shows them all, and every decision. `--data FOLDER` keeps them (on the VPS, the volume
`veilleur`); uat is ignored, since it plays at random. `VEILLEUR_EVOLUTION=off` goes back to the starting configuration.

The grade judges choices, not debates, and its three parts are our own idea of a good debate: change them in
`evolution.py`.

To tune: change an `importance` in `signals.json` and restart both sides. To add a signal: add it to `signals.json`
and compute it in `WerewolfFloor.cs`. Then run `python test_veilleur.py path/to/Awaike`.

The optional modules of Awaike are not used. `duel` and `alias`, tried on 189 blind verdicts (January 2, 2027), did
not pick better: 43.4 % without, 42.9 % with either. The other four need a language model and 1.3 GB of memory.
