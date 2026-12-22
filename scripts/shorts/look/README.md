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
