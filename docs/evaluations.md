# Évaluations automatisées des agents IA

Feuille de route issue de la lecture de l'article d'Anthropic
« Demystifying evals for AI agents » (9 janvier 2026,
https://www.anthropic.com/research/demystifying-evals-for-ai-agents), comparé au code d'AI Arena.

## Vocabulaire de l'article, appliqué à l'arène

| Article | AI Arena |
|---|---|
| Tâche (*task*) | Une configuration de partie : joueurs, rôles, seed, langue |
| Essai (*trial*) | Une partie jouée |
| Résultat (*outcome*) | Le camp gagnant, établi par le moteur |
| Transcription (*transcript*) | Actions enregistrées (pensées, erreurs, tentatives, coûts) et événements |
| Banc d'éval (*eval harness*) | `ArenaOrchestrator` + `MatchRunner` |
| Cadre de l'agent (*agent harness*) | `LlmAgent` + `WerewolfPrompter` + mémoire + personnalité |
| Note par code (*code-based grader*) | Victoire ou défaite, calculée par le moteur |

Rappels de l'article :
- Trois types de notes : par code (rapide, objectif, privilégier), par IA (nuancé, à calibrer),
  humaine (référence, chère). Noter ce que l'agent produit, pas le chemin exact.
- *Capability evals* : taux de réussite bas au départ, une colline à gravir. *Regression evals* :
  près de 100 %, protègent contre les reculs. Les premières deviennent les secondes.
- pass@k : au moins une réussite en k essais. pass^k : k réussites sur k (régularité).
- Commencer tôt avec 20 à 50 tâches tirées de vrais ratés ; tâches sans ambiguïté (deux experts
  rendraient le même verdict) ; jeux de cas équilibrés (là où le comportement doit et ne doit pas
  se produire) ; environnement propre à chaque essai ; lire les transcriptions.

## 1. Déjà en place

- **Note par code sur le résultat** : le moteur décide seul de la victoire.
- **Environnement isolé et reproductible** : hasard issu de la seed uniquement, replay vérifié
  (`MatchReplayer.Verify`), chaque partie part d'un état propre.
- **Conditions contrôlées** : parties classées (`RankedShare`), personnalité neutre et mémoire
  complète pour tous.
- **Transcriptions complètes** : pensées, erreurs, tentatives, coûts, tokens ; lecture dans le
  replay avec « Informations cachées ».
- **Mesures de base** : taux de victoire par modèle et par rôle avec filtres
  (`MatchStore.ModelStatsAsync`, `ModelRoleStatsAsync`, `/api/stats`), coût, actions de repli
  (`Fallbacks`), `ArenaMetrics`.
- **Tests de non-régression du cadre** : faux modèles (`tests/AiArena.Games.Tests/LlmAgentTests.cs`,
  `MatchRunnerTests.cs`).
- **Robustesse** : timeout par décision, nouvel essai avec l'erreur, action de repli, `ModelProbe`.
- **Avis humain partiel** : spectateurs Twitch, prédictions.

## 2. À mettre en place (du meilleur rapport effort/valeur au moins bon)

1. **Notes de comportement calculées depuis les transcriptions** (sans IA, sans coût). Exemples :
   loup qui vote contre un loup ; Voyante qui a vu un loup mais vote pour quelqu'un d'autre ;
   docteur qui ne se protège jamais ou toujours la même personne ; loup qui se dénonce en public ;
   taux de réponses invalides ; tokens et latence par décision.
2. **Batterie de scénarios figés** : rejouer le début d'une vraie partie jusqu'à une décision,
   demander au modèle ce qu'il ferait, vérifier par code. 20 à 50 cas tirés de vrais ratés, avec des
   cas où il ne faut *pas* accuser. À lancer avant chaque changement de `WerewolfPrompter`.
3. **Statistiques honnêtes** : intervalle de confiance et nombre de parties dans le classement ;
   classement ajusté par rôle (Elo ou TrueSkill par camp) ; écart à `RandomAgent`.
4. **Régularité (pass^k)** : même configuration, même seed, mêmes sièges, k fois.
5. **Juge IA par dimension** : cohérence pensée/message, appui sur les faits de la partie,
   persuasion. Un juge par dimension, une sortie « je ne sais pas », calibration sur des cas notés
   à la main.
6. **Prédictions Twitch comme signal humain** : comparer prédiction du public et résultat réel.
7. **Relecture régulière** : annoter des replays depuis l'admin (« coup absurde », « belle
   manipulation ») pour nourrir les scénarios du point 2.

## 3. Difficile

- Pas de bonne réponse pour la stratégie : bien jouer ≠ gagner ; hors cas simples, deux experts ne
  s'accordent pas.
- Isoler la contribution d'un joueur dans un jeu d'équipe.
- Adversaires changeants : le classement dépend du roster.
- Coût de la puissance statistique face aux plafonds de budget.
- Fournisseurs non déterministes : on ne rejoue pas une décision de modèle à l'identique.
- Calibrer un juge IA (notes humaines, biais d'un juge de la même famille qu'un joueur).
- Le Loup-garou est dans les données d'entraînement des modèles.
- Séparer modèle et cadre : tout changement du prompter remet les compteurs à zéro.

## Avancement

- [ ] Point 1 : notes de comportement depuis les transcriptions
- [ ] Point 2 : scénarios figés
- [ ] Point 3 : statistiques honnêtes
- [ ] Point 4 : régularité (pass^k)
- [ ] Point 5 : juge IA
- [ ] Point 6 : prédictions Twitch
- [ ] Point 7 : relecture et annotations
