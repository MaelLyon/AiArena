# Shorts verticaux

Vidéos 1080x1920 tirées de vraies parties, rendues image par image **hors du VPS** (ce dossier, sur n'importe quelle machine avec Chromium, Playwright et ffmpeg).

1. Le workflow « Matches for the shorts » copie les parties déjà diffusées sur la branche `shorts-data` (lecture seule de l'API publique, sans les coûts).
2. Une histoire (`stories/*.json`) dit quoi montrer, par numéros d'éléments de la partie. Qui parle, vote, meurt et son rôle viennent de la partie ; une citation qui n'y est pas mot pour mot est refusée, un total de votes faux aussi. `[DeepSeek]` remplace le prénom du joueur, `…` marque une coupe, `*…*` met en couleur. Les traductions sont écrites à la main et signalées à l'écran.
3. `npm install`, puis `node render.mjs --data <dossier de shorts-data> --story stories/x.json --style trailer|chat|retro|casefile --lang fr|en`. Avec `--check` : une planche d'images seulement, et les textes qui sortent du cadre.

`node --test` vérifie la règle des citations. Rien n'est publié : la mise en ligne se fait à la main.

## Licences

- Sons : calculés par `sound.mjs` (ondes et bruit), aucun enregistrement.
- Polices, paquets `@fontsource` : Inter, Anton, Jersey 10 (SIL Open Font License 1.1), Special Elite (Apache 2.0).
- Images : celles du site (`web/public/pixel`).
