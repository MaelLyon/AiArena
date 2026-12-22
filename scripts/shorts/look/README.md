# Recherche de style : images fixes

Trois directions pour la même scène (le menteur, le vrai Docteur, le loup), rendues avec Blender :
`wood.py` (figurines de bois), `paper.py` (papier découpé), `table.py` (cartes à jouer).

1. `uv venv --python 3.13 bl && uv pip install --python bl/bin/python bpy` ; `npm i @fontsource/im-fell-english` dans `fonts/`.
2. `node logos.cjs` ; écrire `shapes.json` (`WOLF` et `DOCTOR` de `lib.py`) ; `node cards.cjs`.
3. `PCT=40 SPP=48 bl/bin/python wood.py` : aperçu en `out/` ; `PCT=100` pour le 1080x1920.

Formes, cartes et matières dessinées par le code. Police IM Fell English : OFL 1.1. Logos : marques de leurs propriétaires.

`board.py` (plans `SHOT=1..6`, `N` pierres), `names.cjs`, `subs.cjs` et `animatic.py` : brouillon de la scène en cartes, images fixes et voix.
