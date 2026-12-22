# Shorts verticaux

Vidéos 1080x1920 tirées de vraies parties, rendues image par image **hors du VPS** (ce dossier, sur n'importe quelle machine avec Chromium, Playwright et ffmpeg).

1. Le workflow « Matches for the shorts » copie les parties déjà diffusées sur la branche `shorts-data` (lecture seule de l'API publique, sans les coûts).
2. Une histoire (`stories/*.json`) dit quoi montrer, par numéros d'éléments de la partie. Qui parle, vote, meurt et son rôle viennent de la partie ; une citation qui n'y est pas mot pour mot est refusée, un total de votes faux aussi. `[DeepSeek]` remplace le prénom du joueur, `…` marque une coupe, `*…*` met en couleur. Les traductions sont écrites à la main et signalées à l'écran.
3. `npm install`, puis `node render.mjs --data <dossier de shorts-data> --story stories/x.json --style trailer|chat|retro|casefile --lang fr|en`. Avec `--check` : une planche d'images seulement, et les textes qui sortent du cadre.

`node --test` vérifie la règle des citations. Rien n'est publié : la mise en ligne se fait à la main.

## Scènes jouées, avec des voix (essai de style)

`plays/*.json` : une scène courte jouée par des robots sur une petite scène de théâtre, presque sans texte (mêmes règles de citation).

1. `node theatre.mjs --data … --play plays/x.json --lines > lines.json`
2. `python3 voices.py --lines lines.json --model fr_FR-upmc-medium.onnx --match 23 --out voices` (Piper, sur la machine ; modèle : `rhasspy/piper-voices` sur Hugging Face)
3. `node theatre.mjs --data … --play plays/x.json --view retro|3d --voices voices`

Réécouter chaque voix : d'une prise à l'autre, un mot peut être mal prononcé.

## Licences

- Voix : modèle Piper `fr_FR-upmc-medium`, données UPMC « Jessica » et « Pierre » (MaryTTS), CC BY-SA 4.0 : **à créditer dans la description des vidéos**.
- Narrateur : modèle Piper `fr_FR-siwis-medium`, données SIWIS, CC BY 4.0 : à créditer aussi.
- 3D : three.js (MIT).

- Sons : calculés par `sound.mjs` (ondes et bruit), aucun enregistrement.
- Polices, paquets `@fontsource` : Inter, Anton, Jersey 10 (SIL Open Font License 1.1), Special Elite (Apache 2.0).
- Images : celles du site (`web/public/pixel`).
