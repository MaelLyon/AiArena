# Les shorts sur TikTok

Par Buffer (offre gratuite), avec `.github/workflows/shorts-tiktok.yml` et `tools/tiktok.py`.

## Pourquoi Buffer

- L'API de TikTok ne laisse une application non validée publier qu'en privé, et TikTok refuse de valider un outil réservé à ses propres comptes : https://developers.tiktok.com/docs/en/content-sharing-guidelines et https://developers.tiktok.com/docs/en/app-review-guidelines
- Buffer, lui, est accepté par TikTok. Gratuit : 10 vidéos programmées à la fois par compte. Documentation : https://developers.buffer.com

## À faire une fois, par le propriétaire

1. Créer le compte TikTok.
2. Créer un compte gratuit sur https://buffer.com et y relier TikTok.
3. Dans Buffer, « Settings », « API » : nouvelle clé, durée d'un an, avec les droits `account:read`, `posts:read`, `posts:write`, `assets:read` et `assets:write`.
4. La coller dans un secret GitHub nommé `BUFFER_API_KEY` : https://github.com/MaelLyon/AiArena/settings/secrets/actions/new. Jamais dans le chat ni dans le dépôt.

La clé expire au bout d'un an au plus : en refaire une et remplacer le secret.

## Le compte

`aiarena85`. TikTok et Buffer n'ouvrent le profil à aucun outil : il se remplit à la main, dans l'application (Profil, « Modifier le profil »).

- Nom : AI Arena. Identifiant : `ai_arena_`, sinon `ai_arena_live`.
- Photo : `docs/youtube-assets/avatar-800x800.png`, la même que YouTube.
- Bio : « AIs lie. AIs vote. Only one side survives. 🔴 24/7 on Twitch: ai_arena_ »

## Calendrier

Un short sort sur TikTok à la même heure que sur YouTube (18 h, Paris). Les shorts déjà sortis sur YouTube avant l'ouverture du compte sont rattrapés à minuit, un par jour, soit deux par jour le temps du rattrapage (demande du propriétaire, 24/12).

Envoyés le 24/12 : la 25 tout de suite (« Tu peux déjà en publier une ») ; programmés, heure de Paris : 19 le 24/12 à 18 h, 17 le 25/12 à minuit (nuit du 24 au 25), 23 le 25/12 à 18 h, 22 le 26/12 à 18 h. Puis, comme sur YouTube, à 18 h : 24a le 27, 16c le 28, 21a le 29, 18a le 30, 15c le 31. Ensuite, `tiktok_plan.json` (« Programmer les neuf », 24/12) : heures UTC, les mêmes que sur YouTube.

Buffer gratuit garde 10 vidéos programmées au plus : deux fois par jour, le workflow (`fill`) envoie les suivantes de `tiktok_plan.json` dès qu'il y a de la place. N'y inscrire qu'une vidéo dont le propriétaire a accepté la sortie sur TikTok, avec son fichier sur `shorts-tiktok`.

## Le workflow

`gh api -X POST repos/MaelLyon/AiArena/actions/workflows/shorts-tiktok.yml/dispatches -f ref=main -f 'inputs[action]=check'`

- `check` : le compte relié, les brouillons, les vidéos programmées et sorties.
- `draft` avec `story` : un brouillon dans Buffer. Rien n'arrive sur TikTok.
- `plan` avec `story` et `when` : **publique sur TikTok** à cette heure-là. Seulement après le « publie » du propriétaire pour cette vidéo, sur TikTok ; celui de YouTube ne compte pas.
- `move` avec `story` et `when` : déplace un short déjà programmé ; `when=now` le sort tout de suite.
- `fill` : complète Buffer d'après `tiktok_plan.json`.
- `stats` : les chiffres, relevés par Buffer une fois par jour.

La vidéo est `short-<n>.mp4`, cherchée sur la branche `shorts-tiktok`, puis sur `shorts-video` (vidée à chaque envoi YouTube ; `shorts-tiktok` garde les fichiers). Annuler une sortie se fait dans Buffer.

## Légende

Tirée de `publish/<n>.json` : titre, description, « Live 24/7 on Twitch: ai_arena_ », sans lien ni `#shorts`, cinq hashtags au plus. Une clé `tiktok` dans ce fichier la remplace. Pour la lire : `python3 tools/tiktok.py text publish/<n>.json`.

La mention « fait par IA » est toujours envoyée : TikTok l'exige pour les voix réalistes (https://support.tiktok.com/en/using-tiktok/creating-videos/ai-generated-content).

## Reste à vérifier au premier envoi

- Le bas de l'image : la légende de TikTok couvre sans doute le pied `twitch.tv/ai_arena_` (y = 1745) et une partie des sous-titres (à partir de y = 1490). Les mesures publiées vont de 370 à 660 pixels cachés en bas. Regarder sur un téléphone ; remonter les textes seulement avec l'accord du propriétaire.
- Le nombre de vues donné par Buffer pour TikTok.
