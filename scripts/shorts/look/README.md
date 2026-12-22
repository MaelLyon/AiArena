# Recherche de style : images fixes

Trois directions pour la même scène (le menteur, le vrai Docteur, le loup), rendues avec Blender :
`wood.py` (figurines de bois), `paper.py` (papier découpé), `table.py` (cartes à jouer).

1. `uv venv --python 3.13 bl && uv pip install --python bl/bin/python bpy` ; `npm i @fontsource/im-fell-english` dans `fonts/`.
2. `node logos.cjs` ; écrire `shapes.json` (`WOLF` et `DOCTOR` de `lib.py`) ; `node cards.cjs`.
3. `PCT=40 SPP=48 bl/bin/python wood.py` : aperçu en `out/` ; `PCT=100` pour le 1080x1920.

Formes, cartes et matières dessinées par le code. Police IM Fell English : OFL 1.1. Logos : marques de leurs propriétaires.

`board.py` (plans `SHOT=1..6`, `N` pierres), `names.cjs`, `subs.cjs` et `animatic.py` : brouillon de la scène en cartes, images fixes et voix.

Règle des cartes : une IA n'a devant elle que sa vraie carte, face cachée tant que son rôle n'est pas révélé.

Voix : `voices_qwen.py` (`qwen-tts`, modèle `Qwen/Qwen3-TTS-12Hz-1.7B-VoiceDesign`, Apache 2.0) : chaque voix et son jeu sont décrits en toutes lettres. `casting.py` en fait une vidéo de comparaison. Environ 7 s de calcul par seconde de voix sur 4 cœurs. À réécouter : le modèle ajoute parfois un rire ou un bruit avant la phrase.

`voices_takes.py` : une prise par réplique (jamais plusieurs d'un bloc : la voix dérive), jeu retenu, plusieurs essais ; le conteur est cloné de sa prise de casting avec le modèle `…-Base` pour garder le même timbre. « DeepSeek » s'écrit « Dipsik » pour éviter l'accent anglais.

## Vidéo animée

`plan.py` donne les temps (d'après les voix), `anim.py` dessine les images (12 par seconde), `compose.py` ajoute voix, bruitages et musique calculés, sous-titres et carton de fin. Le workflow « Short, frames » partage les images entre 16 machines et pose la vidéo muette sur la branche `shorts-frames` :
`git show origin/shorts-frames:frames.mp4 > frames.mp4 && python compose.py frames.mp4 short.mp4`.
Aperçu local : `PCT=22 SPP=12 python anim.py 0 1 7` (une image sur 7).

## Langues

Anglais d'abord (`LANG_=en`, par défaut) : les répliques des IA sont alors celles de la partie, mot pour mot, ce que vérifie `node check_texts.mjs <shorts-data> texts/23.json`. Pour une autre langue :

1. une entrée dans `texts/23.json` (textes et instant où finit chaque morceau, en part de la voix) ;
2. les noms des cartes dans `cards.cjs`, puis `node cards.cjs` ;
3. les voix `voix/23/23-<n>-<langue>.wav` (`voices_en.py` puis `voices_en_narrator.py <prise>` en exemple) ;
4. le workflow avec cette langue, puis `LANG_=<langue> python compose.py …`.

Les gestes rapides sont dessinés à 24 images par seconde avec un flou de mouvement (`FAST` dans `plan.py`), le reste à 12.

## Une nouvelle partie

`STORY=<partie>` choisit la partie, partout (défaut `23`) : `texts/<partie>.json` (textes), `voix/<partie>/`, `stories/<partie>_plan.py` (plans, temps, bruitages) et `stories/<partie>_draw.py` (ce qui bouge). Le reste est commun. Toujours comparer les répliques à la partie avec `check_texts.mjs`.
