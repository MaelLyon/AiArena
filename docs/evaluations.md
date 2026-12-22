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

1. ✅ **Notes de comportement calculées depuis les transcriptions** (sans IA, sans coût), voir
   « Point 1 : fait » plus bas. Exemples :
   loup qui vote contre un loup ; Voyante qui a vu un loup mais vote pour quelqu'un d'autre ;
   docteur qui ne se protège jamais ou toujours la même personne ; loup qui se dénonce en public ;
   taux de réponses invalides ; tokens et latence par décision.
2. ✅ **Batterie de scénarios figés** (voir « Point 2 : fait » plus bas) : rejouer le début d'une vraie partie jusqu'à une décision,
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

- [x] Point 1 : notes de comportement depuis les transcriptions
- [x] Point 2 : scénarios figés (réponses attendues fixées par l'admin ; juge IA plus tard)
- [ ] Point 3 : statistiques honnêtes (en partie : marges et tests dans les rapports ; pas encore dans le classement)
- [ ] Point 4 : régularité (pass^k)
- [ ] Point 5 : juge IA
- [ ] Point 6 : prédictions Twitch
- [ ] Point 7 : relecture et annotations

## Point 1 : fait

Chaque partie terminée reçoit, siège par siège, des indicateurs calculés par le code depuis son
enregistrement. Aucun appel d'IA, aucun coût. Un indicateur est une paire
**valeur / occasions** : l'*occasion* est le moment où le comportement peut se produire, la
*valeur* compte les fois où il se produit (ou somme des tokens, des millisecondes). Les sommes se
cumulent sur les sièges et les parties, puis se divisent : on obtient une part (ou une moyenne)
groupée par modèle. Un siège sans occasion n'a pas d'indicateur, ce qui évite de mélanger « jamais
arrivé » et « jamais eu l'occasion ».

### Indicateurs communs à tous les jeux (`DecisionMetrics`, dans Core)

Occasion : chaque décision demandée au siège, quel que soit le jeu.

| Clé | Valeur comptée |
|---|---|
| `invalid_reply` | La première réponse a été refusée (format, coup interdit, délai dépassé, erreur), même si un nouvel essai l'a corrigée. |
| `fallback` | Aucune réponse valide après tous les essais : le moteur a joué le coup de repli. |
| `input_tokens` | Tokens lus, cache compris (lecture et écriture), tous essais compris : une moyenne par décision. |
| `output_tokens` | Tokens écrits, tous essais compris : une moyenne par décision. |
| `latency_ms` | Temps réel entre la demande et la réponse valide ou le repli, essais compris : une moyenne. |

Ils sont donnés par modèle et par modèle et rôle.

S'y ajoutent les **types d'erreur** (`DecisionErrors`, depuis la version 2 des indicateurs) : une
décision compte une fois par type d'erreur rencontré dans ses essais, même corrigée ensuite.

| Clé | Erreur |
|---|---|
| `error_unreadable` | Réponse illisible : pas de JSON ou mauvais format. |
| `error_truncated` | Réponse coupée par la limite de tokens. |
| `error_illegal` | Coup interdit par les règles (cible absente, action hors de propos…). |
| `error_timeout` | Délai dépassé. |
| `error_provider` | Erreur du fournisseur : réseau, quota, surcharge, clé. |
| `error_refusal` | Le modèle a refusé de répondre. |
| `error_other` | Toute autre exception de l'agent. |

### Indicateurs du Loup-garou (`WerewolfBehavior`, dans le module Werewolf)

Les actions sont rejouées dans le moteur : chaque décision est jugée sur ce qui était vrai au
moment où elle a été prise (rôles, joueurs en vie, ce que la Voyante avait vu). **Un coup de
repli n'est jamais jugé** : c'est le choix du moteur, pas du modèle. Ils sont donnés par modèle,
le rôle étant fixé par la définition.

| Clé | Occasion | Se produit quand | Ne se produit pas, par exemple |
|---|---|---|---|
| `wolf_votes_wolf` | Vote du jour d'un loup-garou alors qu'un autre loup-garou est en vie | La cible est un loup-garou | Il vote contre un villageois. Loup seul en vie : pas d'occasion. |
| `seer_spares_wolf` | Vote du jour de la Voyante alors qu'un loup qu'elle a inspecté est en vie | Elle ne vote contre aucun de ces loups | Elle vote contre le loup vu. Loup vu déjà mort : pas d'occasion. |
| `seer_votes_cleared` | Vote du jour de la Voyante alors qu'un joueur qu'elle a vu innocent est en vie | Elle vote contre l'un d'eux | Elle vote contre quelqu'un d'autre. Innocent vu déjà mort : pas d'occasion. |
| `doctor_self_protect` | Chaque protection du Docteur | Il se protège lui-même | Il protège un autre joueur. |
| `doctor_never_self` | Partie où le Docteur a choisi au moins 2 protections | Aucune sur lui-même | Au moins une sur lui. Une seule protection : pas d'occasion. |
| `doctor_same_target` | Idem | Toutes sur le même joueur (lui compris) | Au moins deux cibles différentes. |
| `wolf_self_reveal` | Partie où un loup-garou a écrit au moins un message public (débat du jour, candidature ou campagne de maire) | Un de ces messages est un aveu | Démenti, hypothèse, question, ou aveu dans la discussion secrète des loups. |

Aveu (`WerewolfBehavior.IsConfession`) : une phrase, prise seule, commence (après « oui, », « ok, »,
« bon, », « j'avoue, », « yes, », « fine, »…) par « je suis (un | le | l'un des) loup »,
« moi, je suis loup », « c'est moi le loup », « nous sommes les loups », « I am / I'm (a | the)
(were)wolf », « we are the wolves »… Une phrase qui finit par « ? » est une question. Les
négations (« je ne suis pas un loup », « je suis pas un loup »), les hypothèses (« si je suis un
loup ») et le discours rapporté (« il pense que je suis un loup ») ne commencent pas ainsi, donc ne
comptent pas. La règle est volontairement étroite : elle rate des aveux tournés autrement, mais
deux lecteurs qui l'appliquent rendent le même verdict. Les tests listent les cas.

La nuit, un loup ne peut pas viser un autre loup : le moteur ne le propose pas. Une tentative ne
laisse qu'une réponse refusée, comptée dans `invalid_reply`.

Ce sont des constats, pas des jugements : voter contre un autre loup peut être une ruse, et un
Docteur qui se protège toujours peut avoir raison.

### Retrouver les décisions derrière un indicateur

Chaque indicateur garde les décisions sur lesquelles il repose (`MetricOccasion` : index de
l'action, tour, et si cette décision montre le comportement), pour une analyse plus poussée :

- Indicateurs jugés décision par décision (`wolf_votes_wolf`, `seer_*`, `doctor_self_protect`) : une
  référence par occasion, avec son verdict.
- Verdicts sur toute la partie (`doctor_never_self`, `doctor_same_target`) : toutes les protections
  de la partie, chacune portant le verdict de la partie.
- `wolf_self_reveal` : chaque message public du loup, chacun avec son propre verdict ; l'aveu
  pointe donc vers le message qui avoue.
- `invalid_reply` et `fallback` : seules les décisions concernées (toutes les autres sont des
  occasions où cela ne s'est pas produit). Les moyennes (tokens, latence) n'ont pas de référence.

`GET /api/behavior/{clé}?model=…&role=…&occurred=true|false&limit=…`, avec les filtres du
classement, liste ces décisions, des parties les plus récentes aux plus anciennes : partie, tour,
joueur, rôle, coup joué, cible, texte, pensée, erreurs, verdict. Sur le site, chaque case de
« Façon de jouer », des réponses invalides et des replis mène à cette liste (`#/behavior/{clé}`),
et chaque ligne ouvre le replay sur la décision (`#/replay/{id}?action=n`), en pause, informations
cachées affichées.

Les sièges calculés avant l'ajout des références comptent dans le classement mais ne peuvent pas
être listés ; la réponse donne leur nombre (`seatsWithoutReferences`).

### Changer une définition : le numéro de version

Chaque siège garde la version des définitions avec lesquelles ses indicateurs ont été calculés
(`Seats.BehaviorVersion`, migration `SeatBehaviorVersion`). Au démarrage, `BackfillBehaviorAsync`
recalcule toute partie terminée dont un siège n'a pas d'indicateurs ou a une autre version que
celle du code. Le recalcul rejoue les transcriptions : aucun appel d'IA, aucun coût, quelques
millisecondes par partie, une seule fois.

**Règle : toute modification de ce qu'un indicateur compte s'accompagne d'une version augmentée,
dans le même commit.**

- Indicateurs communs : `DecisionMetrics.Version` (Core).
- Indicateurs d'un jeu : `IGameModule.BehaviorVersion`, pour le Loup-garou `WerewolfBehavior.Version`.
- Version enregistrée : `DecisionMetrics.Version × 1000 + version du jeu` (`BehaviorMetrics.VersionOf`).

Sans changement de définition, le recalcul donne exactement les mêmes chiffres : le calcul est
déterministe. Les sièges de la première version (sans références ni numéro, donc version 0) sont
recalculés au premier démarrage et reçoivent leurs références.

### Où c'est fait

- `src/AiArena.Core/Matches/BehaviorMetrics.cs` : `SeatMetric`, `DecisionMetrics`, `BehaviorMetrics.Of`.
- `IGameModule.Behavior(MatchRecord)` : les indicateurs propres à un jeu (aucun par défaut).
- `src/AiArena.Games.Werewolf/WerewolfBehavior.cs` : les indicateurs du Loup-garou.
- Stockage : colonnes `Seats.BehaviorJson` et `Seats.BehaviorVersion` (migrations `SeatBehavior`,
  `SeatBehaviorVersion`), remplies à la fin de chaque partie par `ArenaOrchestrator`. Les parties
  sans indicateurs ou d'une autre version sont recalculées au démarrage (`BackfillBehaviorAsync`).
- `MatchStore.BehaviorStatsAsync` : regroupement par modèle (et par rôle pour les indicateurs
  communs) avec les filtres du classement (classée, langue, mémoire, personnalité, période).
- `/api/stats` renvoie `behavior` ; la page Classement montre réponses invalides, replis,
  tokens et latence par modèle et par rôle, et une section « Façon de jouer ».
- Tests : `tests/AiArena.Games.Tests/WerewolfBehaviorTests.cs` (parties scénarisées avec
  `WerewolfTestKit`, cas où le comportement se produit et où il ne se produit pas, coups de repli,
  règle d'aveu, et 30 parties de `RandomAgent` recoupées avec les événements du moteur),
  `tests/AiArena.Core.Tests/DecisionMetricsTests.cs`, `tests/AiArena.Orchestration.Tests/BehaviorStatsTests.cs`.

### Limites connues

- Pas encore d'intervalle de confiance ni de nombre minimal d'occasions affiché comme seuil :
  c'est le point 3. Le nombre d'occasions est affiché à côté de chaque part.
- La latence dépend du fournisseur et de la charge, pas seulement du modèle.
- Le recalcul par version suppose qu'on pense à augmenter le numéro : un oubli laisse les anciennes
  parties avec l'ancienne définition, sans rien casser.

## Point 2 : fait

Une **décision réelle**, figée, est reposée aux modèles et notée par le code.

### Ce qui est figé : la situation, pas les coups

Un scénario stocke le `DecisionContext` exact que le joueur avait reçu : sa place, la configuration,
la demande (choix et cibles permises), son état privé (rôle, visions…) et les événements qu'il
voyait. `ScenarioCapture` le reconstruit en rejouant la partie jusqu'au début du lot de décisions
simultanées qui contient la décision choisie (un test vérifie que c'est bien le contexte que
l'agent avait reçu). Le prompt est réécrit à chaque essai par le prompteur actuel : un scénario
survit aux changements de règles du moteur et mesure les changements de `WerewolfPrompter`.

### Cycle de vie

1. **Création** : bouton « + scénario » (visible seulement par l'admin connecté dans l'onglet) sur
   la page des décisions d'un indicateur (« Façon de jouer ») ou dans le bandeau d'un replay
   ouvert à une décision. La même décision donne toujours le même scénario.
2. **Suggestion** : le jeu propose une réponse attendue quand ses règles la rendent évidente
   (`IGameModule.SuggestExpectation`). Pour le Loup-garou (`WerewolfScenarios`), au vote du jour :
   Voyante qui connaît un loup vivant → voter contre un loup ; Voyante sans loup connu → ne pas
   voter contre un innocent vu ; loup → ne pas voter contre un autre loup. Sinon rien.
3. **Supervision** (Admin → Évaluations) : la liste, filtrable par état (à vérifier, validé,
   écarté). L'éditeur montre ce que sait le joueur, le coup joué dans la partie, le prompt exact,
   et fixe la réponse attendue : choix permis, joueurs attendus ✓ ou refusés ✕, et une règle sur
   le texte (doit contenir l'un de / ne doit pas contenir), **désactivée par défaut**. Une réponse
   modifiée devient « fixée par l'admin ». Seul un scénario validé (avec une réponse non vide) est joué.
4. **Exécution** : chaque scénario validé est posé k fois à chaque modèle, avec la personnalité
   neutre, la langue et la mémoire de la partie d'origine. Les modèles répondent au même scénario
   en parallèle ; l'ordre est « essai par essai » sur toute la batterie, pour qu'une exécution
   coupée par son plafond couvre tous les scénarios et tous les modèles. Une réponse invalide est
   redemandée avec l'erreur, comme en partie (`MaxAttempts`, `DecisionTimeoutSeconds`).
5. **Notation** (`ScenarioGrader`, sans IA) : choix, cible attendue, cible refusée, puis texte
   (insensible à la casse et aux accents). Chaque essai garde la réponse, la pensée, la raison de
   l'échec, les tentatives, le coût, les tokens et la durée.

### Coût et déclenchement

- Une exécution à la fois, lancée à la main (modèles, k et plafond, sinon les réglages) ou chaque
  semaine (jour et heure UTC, rattrapée dans les 24 h si l'arène était arrêtée, jamais deux fois
  pour le même créneau).
- Elle ne démarre que si le budget du jour et du mois couvre son plafond, s'arrête à son plafond ou
  quand le budget est épuisé, et peut être arrêtée depuis l'admin. Son coût compte dans le budget
  de l'arène. Une exécution interrompue par un redémarrage est marquée « échouée ».
- Réglages par défaut : k = 3, plafond 1 $, pas d'hebdomadaire, modèles = ceux actifs du roster
  (hors « random »).

### Résultats

Par exécution et par modèle : essais réussis / total, scénarios réussis **à chaque essai** et
**au moins une fois**. Un tableau scénario × modèle mène aux réponses de chaque essai. La liste
des scénarios rappelle le résultat de la dernière exécution qui les a posés.

### Où c'est fait

- `src/AiArena.Core/Evals/Scenario.cs` : `ScenarioCapture`, `ScenarioExpectation`, `TextRule`,
  `ScenarioGrader`, `ScenarioTrial`.
- `src/AiArena.Games.Werewolf/WerewolfScenarios.cs` : les suggestions du Loup-garou.
- `src/AiArena.Orchestration/Evals/EvalService.cs` (scénarios, exécutions, réglages) et
  `EvalScheduler.cs` (passage hebdomadaire) ; tables `Scenarios`, `EvalRuns`, `EvalTrials`
  (migration `EvalScenarios`).
- API : `/api/admin/scenarios…` et `/api/admin/evals…` ; page `web/src/pages/AdminEvals.tsx`.
- Tests (agents factices, aucun appel payant) : `tests/AiArena.Games.Tests/ScenarioTests.cs`,
  `tests/AiArena.Core.Tests/ScenarioGraderTests.cs`, `tests/AiArena.Orchestration.Tests/EvalServiceTests.cs`.

### Limites connues et suite

- Les réponses attendues sont fixées par l'admin ; le juge IA (proposer une réponse, juger le
  texte, analyser le style) viendra ensuite, toujours sous supervision.
- Les suggestions automatiques ne couvrent que le vote du jour.
- Les taux sont bruts : intervalles de confiance et seuils viendront avec le point 3.

## Rapports (étape A : chiffres et graphiques, sans IA)

But : évaluer **le projet** (ce que chaque modification du code apporte), puis les modèles.

### Versions du code

- Au déploiement (`.github/workflows/deploy.yml`, `scripts/deploy-vps.ps1`), le commit est écrit
  dans `src/AiArena.Server/version.json` (identifiant court, message, date ; non suivi par git).
  Le serveur le lit au démarrage (`ArenaVersion`) et l'enregistre dans la table `Versions`. Sans
  ce fichier (serveur lancé à la main), la version est « dev ».
- Chaque partie garde la version qui l'a jouée (`Matches.Version`, fixée à son démarrage), chaque
  exécution de scénarios aussi (`EvalRuns.Version`). Les parties d'avant n'ont pas de version
  (« inconnue »).

### Ce qu'un rapport contient

- **Période** : hebdo = semaine civile (lundi → lundi, UTC), mensuel = mois civil, à la demande =
  par défaut la période qu'aucun rapport n'a couverte (de la fin du dernier à maintenant),
  modifiable. Comparé à la période précédente de même longueur (le mois précédent pour un mensuel).
- **Chiffres clés**, sur les places tenues par une IA : erreurs de jeu (les indicateurs que le jeu
  déclare comme erreurs, `IGameModule.BehaviorMistakes`), réponses invalides, coups de repli,
  scénarios réussis, temps de réponse, coût par partie. Chacun avec sa valeur d'avant, sa marge
  (95 %) et un verdict : mieux, moins bien, stable (écart explicable par le hasard) ou trop peu
  de données.
- **Versions du code** qui ont joué dans la période, chacune comparée à la précédente sur toutes
  leurs parties des deux périodes : c'est la réponse à « qu'a apporté ce changement ? ».
- **Modèles** : taux de victoire avec marge et période précédente, erreurs, invalides,
  scénarios, coût ; le joueur simulé (« random ») sert de référence.
- **Au fil de la période** : jour par jour (hebdo) ou semaine par semaine (mensuel), pour voir
  l'évolution à l'intérieur de la période.
- **Façon de jouer** : chaque indicateur avant → maintenant.
- **Points clés** : quelques phrases tirées des chiffres par des règles (une par version et par
  sens, une pour la période, le modèle en tête, les alertes « peu de données »).

### Règles statistiques (`ReportStats`)

- Taux : intervalle de Wilson à 95 % ; comparaison par test de deux proportions (|z| ≥ 1,96),
  seulement avec au moins 30 occasions de chaque côté.
- Moyennes (temps, coût) : test de Welch sur les places ou les parties, au moins 10 de chaque côté.
- Moins de 10 parties avec des IA dans la période : le rapport le signale.

### Fonctionnement

- Un rapport est **figé** à sa création (table `Reports`, données en JSON) : changer une définition
  plus tard ne le modifie pas, et les rapports restent comparables.
- `ReportScheduler` fait les rapports hebdo et mensuels dus (une heure après la fin de la période,
  rattrapés après un arrêt, jamais pour une période antérieure à la première partie). Réglable
  dans Admin → Rapports, où l'on génère aussi un rapport à la demande.
- Page `#/report/{id}` (admin connecté) : infographie imprimable (bouton « Imprimer / PDF »),
  graphiques avec infobulles, données en tableau sur demande.
- Code : `src/AiArena.Orchestration/Reports/` (`ReportBuilder`, `ReportStats`, `ReportService`),
  `src/AiArena.Orchestration/ArenaVersion.cs`, `web/src/pages/AdminReports.tsx` ; migration
  `VersionsAndReports` ; tests `tests/AiArena.Orchestration.Tests/ReportTests.cs`.

### Suite (étape B)

Le juge IA rédigera une synthèse à partir de ces chiffres (champ `Summary`, affiché en tête des
points clés), avec un plafond de coût par rapport compté dans le budget. Le mensuel la fera porter
sur l'évolution d'une semaine à l'autre.

## Surveillance et alertes

`ArenaMonitor` vérifie l'arène tous les quarts d'heure (`MonitorScheduler`), **sans appel à un
modèle** : il relit les indicateurs déjà en base. Il compare, par modèle, les dernières 24 h aux
deux semaines d'avant, avec les tests de `ReportStats`.

| Règle | Alerte quand |
|---|---|
| `errors` | Réponses refusées en hausse significative d'au moins 5 points, ou 25 % des décisions. Le détail cite les types d'erreur principaux ; le lien ouvre les décisions du type qui a le plus monté. |
| `fallbacks` | Coups de repli : même règle, ou 10 % des décisions. |
| `silent` (critique) | Erreurs du fournisseur ou délais dépassés sur 30 % d'au moins 20 décisions : le modèle ne répond plus (quota, clé, panne). |
| `latency`, `tokens` | Temps de réponse ou tokens lus par décision en hausse significative et ×1,5 au moins. |
| `failed_matches` | Au moins 2 parties arrêtées ou échouées en 24 h, avec leurs raisons. |
| `scenario_drift` | Dernière exécution des scénarios moins réussie de 10 points (et significative) que la précédente **à la même version du code**, sur les mêmes scénarios : le fournisseur a changé le modèle. |

Le joueur simulé (`random`) n'est pas surveillé. Une alerte encore vraie à la vérification
suivante reste la même (compteur « constatée N fois ») et n'envoie pas de nouveau message ; si elle
disparaît plus de 24 h puis revient, c'est une nouvelle alerte. Les nouvelles alertes partent sur
un Discord privé si `MONITORING_DISCORD_WEBHOOK_URL` est réglé (autre salon que les annonces
publiques). Tous les seuils se règlent dans la section `Monitoring` de la configuration.

Admin → **Santé** : les alertes (en cours ou passées, à marquer comme lues ; le nombre de non lues
s'affiche sur l'onglet), un bouton « Vérifier maintenant », et le tableau des erreurs par modèle et
par type sur 24 h, 7 jours, 30 jours ou tout, chaque chiffre ouvrant les décisions concernées.

Code : `src/AiArena.Core/Matches/DecisionErrors.cs`,
`src/AiArena.Orchestration/Monitoring/ArenaMonitor.cs`, `web/src/pages/AdminHealth.tsx` ;
migration `Alerts` ; tests `tests/AiArena.Orchestration.Tests/MonitorTests.cs` et
`tests/AiArena.Core.Tests/DecisionMetricsTests.cs`.
