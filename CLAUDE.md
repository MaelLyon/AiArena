# Consignes pour Claude

- Répondre en français.
- Travailler directement sur `main` (jusqu'à nouvel ordre du propriétaire). Faire `git pull` avant
  de pousser : plusieurs sessions poussent sur `main`.
- Une fonctionnalité terminée et vérifiée (`dotnet test` ; dans `web/` : `npx tsc --noEmit` et
  `node scripts/check-games.mjs`) est poussée puis déployée, sans demander.
- Déployer avec le workflow, qui attend seul qu'aucune partie ne soit à l'antenne avant de
  redémarrer :
  `gh api -X POST repos/MaelLyon/AiArena/actions/workflows/deploy.yml/dispatches -f ref=main`
  puis suivre `gh api repos/MaelLyon/AiArena/actions/runs`. Ne pas couper une partie : l'option
  `-f 'inputs[force]=true'` seulement si le propriétaire le demande.
- Le VPS est limité en processeur : rien de coûteux en continu sur la page `#/stream`.
