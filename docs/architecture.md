# Carte de l'arène

Ce que fait l'arène et où c'est dans le code. Les schémas s'affichent sur GitHub (Mermaid).

**Version explorable** : l'onglet « Carte » de l'administration montre le même contenu en graphe
interactif (cliquer un bloc pour voir son rôle, ce qu'il utilise, ce qui l'utilise et son code).
Ce graphe est lu dans le code : services et paramètres de leurs constructeurs, tables utilisées,
services appelés par chaque route, routes appelées par chaque page. Les descriptions viennent du
catalogue ci-dessous.

**Tenue à jour** : `tests/AiArena.Orchestration.Tests/ArchitectureDocTests.cs` échoue si un
service enregistré, une table, une route d'API, une page du site ou un jeu n'est pas cité ici
(entre accents graves, par exemple `EvalService`), ou si un bloc du graphe n'a pas de description.
Si le graphe a changé, le test réécrit `src/AiArena.Server/architecture-map.json` et échoue une
fois : il suffit de committer ce fichier. Un nouvel élément s'ajoute dans le catalogue en bas, et
dans un schéma s'il change le parcours.

## 1. Vue d'ensemble

```mermaid
flowchart TB
    IA["Fournisseurs d'IA<br/>Anthropic, OpenAI, Google, Mistral, xAI…"]

    subgraph Gen["Génération"]
        direction LR
        JEU["Jeux déterministes<br/>(Core + Loup-garou)"] --> ORCH["Orchestrateur<br/>planifie, joue, reprend"]
        BUD["Budget et roster"] --> ORCH
    end

    DB[("Base de données<br/>parties, actions, indicateurs,<br/>scénarios, rapports")]

    subgraph Antenne["Diffusion"]
        direction LR
        BC["Chaîne au rythme de lecture<br/>(SignalR)"] --> BET["Twitch : paris, chat,<br/>récompenses, clips"]
    end

    subgraph Qualite["Amélioration continue"]
        direction LR
        SCN["Scénarios figés"] ~~~ REP["Rapports"] ~~~ MON["Surveillance<br/>et alertes"]
    end

    subgraph Ecrans["Écrans"]
        direction LR
        SITE["Site : direct,<br/>replays, classement"] ~~~ STREAM["Scène de stream"] ~~~ EXT["Extension Twitch"] ~~~ ADMIN["Administration<br/>(règle tout le reste)"]
    end

    IA <--> ORCH
    ORCH --> DB
    DB --> Antenne
    DB <--> Qualite
    SCN <--> IA
    Antenne --> Ecrans
    STREAM -->|"streamer (ffmpeg)"| TW["Twitch"]
    BET --> TW
    MON -.->|"alertes admin"| DISC["Discord"]
```

## 2. Le cycle d'une partie

```mermaid
flowchart TD
    A["Tirage de la partie<br/>(LineupGenerator : joueurs, modèles,<br/>personnalités, mémoire)"] --> B{"Budget suffisant ?<br/>(BudgetGuard)"}
    B -- non --> W["Attente"]
    B -- oui --> C["Modèles joignables ?<br/>(ModelProbe)"]
    C --> D["Partie jouée<br/>(MatchRunner : décisions simultanées,<br/>LlmAgent ou RandomAgent)"]
    D -->|"chaque action"| E[("Actions et événements")]
    D --> F["Fin : résultat, coût,<br/>indicateurs par place, version du code"]
    F --> G["File de diffusion"]
    G --> H["À l'antenne au rythme de lecture<br/>(ChannelBroadcaster, TimelinePacer)"]
    H --> I["Pari Twitch ouvert puis réglé<br/>(BettingService)"]
    F --> J["Replay vérifié<br/>(MatchReplayer)"]
    J --> K["Décision figée en scénario<br/>(ScenarioCapture)"]
    F --> L["Rapports de la période"]
```

## 3. La boucle d'amélioration

```mermaid
flowchart LR
    DEP["Déploiement<br/>(commit → version.json)"] --> PLAY["Parties jouées<br/>avec cette version"]
    PLAY --> IND["Indicateurs :<br/>erreurs, invalides, latence, coût"]
    IND --> CASES["Décisions en cause<br/>(page « Façon de jouer », replay)"]
    CASES --> SCN["Scénario figé,<br/>validé par l'admin"]
    SCN --> RUN["Exécutions k fois par modèle<br/>(manuelle ou hebdo, plafonnée)"]
    PLAY --> REP["Rapport : période contre période,<br/>version contre version"]
    RUN --> REP
    REP --> FIX["Modification du prompt,<br/>des règles ou du roster"]
    FIX --> DEP
```

## 4. Déploiement (VPS)

```mermaid
flowchart LR
    GH["GitHub Actions"] -->|"tests, puis demande"| BR[("branche git deploy")]
    VPS -->|"lit chaque minute<br/>(pull-deploy.sh)"| BR
    GH -->|"suit /deploy-status.json"| VPS
    VIT["vitrine : Caddy (HTTPS)<br/>projet à part, /opt/vitrine"] --> PRD & UAT
    subgraph VPS["VPS (docker compose)"]
        PRD["app-prd"]
        UAT["app-uat"]
        PRD & UAT --> PG[("PostgreSQL")]
        STR["streamer :<br/>navigateur + ffmpeg"] -->|"#/stream"| PRD
        BAK["backup"] --> PG
    end
    STR -->|"RTMP"| TWITCH["Twitch"]
```

## Catalogue

### Projets

| Projet | Rôle |
|---|---|
| `AiArena.Core` | Contrats des jeux et des agents, moteur de partie, replay, indicateurs communs, scénarios. Aucune dépendance. |
| `AiArena.Games.Werewolf` | Le Loup-garou : moteur, prompt, indicateurs et suggestions de scénarios. |
| `AiArena.Games` | Le catalogue des jeux (`GameCatalog`). |
| `AiArena.Providers` | Appels aux fournisseurs d'IA, prix, liste des modèles. |
| `AiArena.Orchestration` | Tout ce qui tourne : génération, base, diffusion, paris, évaluations, rapports. |
| `AiArena.Server` | Le serveur web : API, SignalR, site, administration. |
| `AiArena.Orchestrator` | Génération seule, en ligne de commande (`run`, `status`). |
| `AiArena.Simulator` | Une partie en console, pour essayer le moteur et le prompt. |

### Jeux

| Jeu | Code |
|---|---|
| `werewolf` | `WerewolfModule` : `WerewolfEngine` (règles), `WerewolfPrompter` (prompt), `WerewolfBehavior` (indicateurs), `WerewolfScenarios` (suggestions). Web : `web/src/games/werewolf/`. |

### Services (injection de dépendances, `ArenaServices`)

| Service | Rôle |
|---|---|
| `ArenaSettings` | Réglages de l'arène (fichier, variables d'environnement). |
| `ArenaVersion` | Le commit en production, lu dans `version.json`, gardé par partie et par exécution. |
| `PricingCatalog` | Prix par million de tokens de chaque modèle. |
| `GameModuleCatalog` | Les jeux disponibles et ce que chacun apporte : prompt, indicateurs, paris, scénarios. |
| `GameRegistry` | Crée le moteur d'un jeu à partir de son nom, pour jouer ou rejouer une partie. |
| `ChatModelFactory` | Un client par fournisseur (`anthropic:`, `openai:`, `google:`…), clés depuis l'environnement. |
| `AgentFactory` | Un agent par place : `LlmAgent` ou `RandomAgent` (« random »). |
| `LineupGenerator` | Tire joueurs, modèles, personnalités et mémoire de chaque partie. |
| `MatchStore` | Lecture et écriture des parties, statistiques du classement. |
| `BudgetGuard` | Dépense du jour et du mois, calculée depuis la base : dit si une partie ou une exécution peut partir. |
| `BudgetLimitsService` | Plafonds du mois, du jour et par partie, réglables depuis l'administration. |
| `StreamSoundService` | Volumes de la musique et des bruitages du stream, réglables depuis l'administration. |
| `RosterService` | Modèles en jeu et leurs poids, réglables. |
| `ModelProbe` | Vérifie qu'un modèle répond avant de lui confier une place. |
| `ModelLister` | Liste les modèles proposés par un fournisseur (admin). |
| `ArenaDbContext` | Accès à la base (EF Core) : SQLite en local, PostgreSQL en production. |
| `ArenaHealthCheck` | Répond à `/health` : base, générateur et chaîne en vie. |
| `ExtensionCors` | Autorise l'extension Twitch (autre domaine) à lire l'API. |
| `ArenaMetrics` | Compteurs de supervision et signes de vie pour `/health`. |
| `ArenaOrchestrator` | Planifie, joue, reprend et enregistre les parties ; recalcule les indicateurs. |
| `EvalService` | Scénarios figés : création, supervision, exécutions plafonnées et notation par le code. |
| `EvalScheduler` | Lance l'exécution hebdomadaire des scénarios, si elle est activée. |
| `ReportService` | Calcule et garde les rapports : chiffres, tendances, versions, points clés. |
| `ReportScheduler` | Crée les rapports hebdomadaires et mensuels une heure après la fin de leur période. |
| `ArenaMonitor`, `MonitorSettings` | Surveillance sans appel à un modèle : compare les dernières 24 h aux deux semaines d'avant, par modèle (erreurs par type, replis, appels en échec, temps de réponse, tokens), compte les parties arrêtées et les scénarios moins réussis à code égal ; garde les alertes et prévient le Discord de l'administrateur. |
| `MonitorScheduler` | Lance les vérifications d'`ArenaMonitor` tous les quarts d'heure. |
| `BroadcastSettings` | Réglages de la chaîne : rythme de lecture, pauses entre parties. |
| `ChannelState` | Où en est la chaîne : la partie à l'antenne et ce qui a déjà été montré. |
| `ChannelBroadcaster` | Met les parties à l'antenne une à une, au rythme de lecture (`TimelinePacer`, `MatchTimeline`). |
| `IChannelPublisher`, `SignalRChannelPublisher` | Pousse chaque moment de la partie aux navigateurs connectés. |
| `ChannelHub` | Le point de connexion temps réel (`/hubs/channel`) : donne à un nouveau spectateur ce qu'il a manqué. |
| `BettingService`, `IChannelObserver` | Paris : ouvre une prédiction quand une partie passe à l'antenne et la règle à la fin, avec le délai de la vidéo. |
| `IBettingPlatform`, `TwitchBettingPlatform` | Crée, verrouille et règle les prédictions par l'API de Twitch. |
| `TwitchConnection` | Le compte Twitch de la chaîne : connexion depuis l'administration, jeton gardé en base. |
| `BettingSettings`, `TwitchSettings` | Réglages des paris et identifiants de l'application Twitch. |
| `BettorBoard` | Les spectateurs qui ont parié : gains et pertes, pour le classement du site et du stream. |
| `TwitchApi` | Appels à l'API de Twitch au nom de la chaîne, jeton renouvelé ; partagé par toutes les fonctions Twitch. |
| `TwitchEventSub`, `ITwitchEventHandler` | Écoute les événements de la chaîne (chat, récompenses) par WebSocket et les passe aux fonctions qui les attendent. |
| `ChatCommands` | Répond dans le chat : !pari, !classement, !moi, !partie, !arena. |
| `TwitchRewards` | Récompenses en points de chaîne qui façonnent les prochaines parties (une IA, un rôle, une personnalité). |
| `ViewerWishes` | Les souhaits des spectateurs pour les prochaines parties, gardés jusqu'à ce qu'une partie les prenne. |
| `TwitchClips` | Clips des moments forts, au moment où la vidéo les montre ; gardés pour le site et annoncés dans le chat. |
| `StreamTitle` | Garde le titre du stream sur la partie à l'antenne. |
| `TwitchFollowers` | Les abonnés de la chaîne : leur nombre, l'objectif affiché et les derniers, remerciés sur le stream. |
| `DiscordAlerts` | Prévient un salon Discord quand une nouvelle partie passe à l'antenne. |
| `LiveSlots`, `LiveSlotSettings` | Créneaux en direct annoncés : à heure fixe, demande des parties neuves (mode à la demande). |
| `TwitchSchedule` | Inscrit les créneaux en direct au planning Twitch de la chaîne. |
| `HighlightCurator`, `CuratorSettings` | Un petit modèle lit chaque partie jouée (messages, votes, pensées) et choisit ses meilleurs moments : titre, légende, contexte et lignes de la scène, pour les scripts de shorts et les clips des rediffusions ; coût compté dans le budget. |

### Données (tables, `ArenaDbContext`)

| Table | Contenu |
|---|---|
| `Matches` | Une partie : configuration, statut, résultat, coût, version du code. |
| `Seats` | Une place : modèle, profil, rôle, victoire, coût, indicateurs (`BehaviorJson`). |
| `Actions` | Chaque décision : coup, pensée, erreurs, tokens, durée. |
| `Events` | Chaque événement du moteur. |
| `Settings` | Réglages modifiés depuis l'administration (roster, budget, Twitch, évaluations, rapports). |
| `Scenarios` | Décisions figées et leur réponse attendue. |
| `EvalRuns` | Exécutions de la batterie : modèles, essais, coût, version du code. |
| `EvalTrials` | Chaque réponse d'un modèle à un scénario, et sa note. |
| `Versions` | Les commits vus en production. |
| `Reports` | Les rapports, figés. |
| `Alerts` | Les alertes de la surveillance : constatées, revues, lues. |
| `BettorResults` | Ce que chaque spectateur a parié sur chaque prédiction réglée (les dix plus gros paris par réponse). |
| `Clips` | Les clips des moments forts, par partie. |
| `Curations` | Les moments choisis par le modèle pour chaque partie, et le coût de l'appel. |

### API

Déclarée dans `ArenaApi` (et `Program.cs` du serveur).

Publique (lecture seule, limitée en débit) :

| Route | Rôle |
|---|---|
| `/api/channel` | Ce que montre la chaîne. |
| `/api/matches` | Parties récentes, et leur chronologie pour les replays. |
| `/api/stats` | Classement, victoires par rôle, indicateurs. |
| `/api/veilleur` | Débats déjà diffusés et configurations du Veilleur, pour le jugement quotidien de Claude (`deploy/veilleur/JURY.md`). |
| `/api/behavior` | Les décisions derrière un indicateur. |
| `/api/bettors` | Classement des parieurs, et derniers paris gagnants pour le bandeau du stream. |
| `/api/clips` | Les derniers clips des moments forts. |
| `/api/followers` | Nombre d'abonnés, objectif et derniers abonnés, pour le stream. |
| `/api/live-slot` | Le créneau en direct en cours ou le prochain, pour le stream et le site. |
| `/r` | Lien de partage d'un replay, avec la carte d'aperçu lue par Discord, X… |
| `/hubs/channel` | La chaîne en temps réel (SignalR). |
| `/health` | État du serveur, du générateur et de la chaîne. |
| `/twitch/callback` | Retour de Twitch après connexion du compte. |

Administration (en-tête `X-Admin-Token`) :

| Route | Rôle |
|---|---|
| `/api/admin/short-scripts` | Scripts de shorts à monter à la main : moments choisis, scène citée mot pour mot, titre et légende ; et nouveau choix pour une partie. |
| `/api/admin/status` | Tableau de bord : budget, partie à l'antenne, file, parties arrêtées. |
| `/api/admin/setup` | Ce qu'on peut régler pour une nouvelle partie (joueurs, rôles, profils). |
| `/api/admin/matches` | Demander, retirer, arrêter, reprendre une partie. |
| `/api/admin/skip` | Passer la partie à l'antenne. |
| `/api/admin/roster` | Modèles en jeu et leurs poids. |
| `/api/admin/models` | Modèles proposés par un fournisseur, pour compléter le roster. |
| `/api/admin/budget` | Plafonds de dépense. |
| `/api/admin/stream-sound` | Volumes de la musique et des bruitages du stream. |
| `/api/admin/betting` | État des paris et délai de la vidéo. |
| `/api/admin/twitch` | Connexion du compte Twitch de la chaîne. |
| `/api/admin/scenarios` | Scénarios figés : création, supervision, prompt exact. |
| `/api/admin/evals` | Exécutions de la batterie, résultats, réglages. |
| `/api/admin/reports` | Rapports : liste, génération, réglages. |
| `/api/admin/alerts` | Alertes : liste, vérification immédiate, lecture. |
| `/api/admin/map` | La carte explorable (onglet « Carte »), générée depuis le code. |

### Site (`web/`)

| Page | Route | Rôle |
|---|---|---|
| `Live.tsx` | `#/` | Le direct. |
| `Lists.tsx` | `#/schedule`, `#/replays`, `#/ranking`, `#/bettors`, `#/behavior/{indicateur}` | Programmation, replays et clips, classement, parieurs, décisions derrière un indicateur. |
| `Replay.tsx` | `#/replay/{id}` | Un replay, éventuellement ouvert à une décision. |
| `Stream.tsx` | `#/stream` | La scène 16:9 filmée par le streamer. |
| `Admin.tsx` | `#/admin` | Administration : direct, modèles et budget, Twitch, shorts, analyse, santé, carte. L'onglet « Shorts » montre aussi le planning YouTube (`ShortCalendar`), lu sur la branche `shorts-calendar` que le workflow « Short, YouTube » remplace après chaque action et trois fois par jour. |
| `AdminEvals.tsx` | onglet « Analyse », « Évaluations » | Scénarios et exécutions. |
| `AdminReports.tsx` | onglet « Analyse », « Rapports », `#/report/{id}` | Rapports et leur infographie. |
| `AdminHealth.tsx` | onglet « Santé » | Alertes de la surveillance et tableau des erreurs par modèle et par type, chaque chiffre menant aux décisions. |
| `AdminMap.tsx` | onglet « Carte » | Cette carte, explorable : blocs, liens, rôle et code de chacun. |
| `web/src/extension/` | Extension Twitch | Vignettes des joueurs et conversation par-dessus la vidéo (voir `docs/twitch-extension.md`). |

### Documentation

- `README.md` : installation, commandes, déploiement.
- `docs/evaluations.md` : feuille de route des évaluations, indicateurs, scénarios, rapports.
- `docs/twitch-extension.md` : l'extension Twitch.
