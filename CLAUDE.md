# Consignes pour Claude

- Répondre en français.
- Travailler directement sur `main` (jusqu'à nouvel ordre du propriétaire). Faire `git pull` avant
  de pousser : plusieurs sessions poussent sur `main`.
- Une fonctionnalité terminée et vérifiée (`dotnet test` ; dans `web/` : `npx tsc --noEmit` et
  `node scripts/check-games.mjs`) est poussée puis déployée, sans demander.
- Tout déploiement passe par git, jamais par SSH : ni `ssh`, ni `scp`, ni `scripts/deploy-vps.ps1`,
  même depuis un PC qui a la clé. Le workflow dépose une demande sur la branche `deploy`, que le VPS
  lit chaque minute (`deploy/pull-deploy.sh`) ; ne pas pousser soi-même sur cette branche. Si un
  déploiement échoue, le relancer ; si ça ne suffit pas, le dire au propriétaire.
- Déployer avec le workflow, qui attend seul qu'aucune partie ne soit à l'antenne avant de
  redémarrer :
  `gh api -X POST repos/MaelLyon/AiArena/actions/workflows/deploy.yml/dispatches -f ref=main`
  puis suivre `gh api repos/MaelLyon/AiArena/actions/runs`. Ne pas couper une partie : l'option
  `-f 'inputs[force]=true'` seulement si le propriétaire le demande.
- Le VPS est limité en processeur : rien de coûteux en continu sur la page `#/stream`.
- Shorts YouTube : lire `scripts/shorts/DECISIONS.md` (décisions du propriétaire) avant d'y toucher, et y noter
  toute nouvelle remarque qui vaut pour la suite.
