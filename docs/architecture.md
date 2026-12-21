# Carte de l'arène

Ce que fait l'arène et où c'est dans le code. Les schémas s'affichent sur GitHub (Mermaid).

**Tenue à jour** : `tests/AiArena.Orchestration.Tests/ArchitectureDocTests.cs` échoue si un
service enregistré, une table, une route d'API, une page du site ou un jeu n'est pas cité ici
(entre accents graves, par exemple `EvalService`). Un nouvel élément s'ajoute dans le catalogue
en bas, et dans un schéma s'il change le parcours.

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
        BC["Chaîne au rythme de lecture<br/>(SignalR)"] --> BET["Paris Twitch"]
    end

    subgraph Qualite["Amélioration continue"]
        direction LR
        SCN["Scénarios figés"] ~~~ REP["Rapports"]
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
    GH["GitHub Actions<br/>ou deploy-vps.ps1"] -->|"tests, archive,<br/>version.json"| VPS
    subgraph VPS["VPS (docker compose)"]
        CADDY["Caddy (HTTPS)"] --> PRD["app-prd"]
        CADDY --> UAT["app-uat"]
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
| `GameModuleCatalog`, `GameRegistry` | Les jeux disponibles. |
| `ChatModelFactory` | Un client par fournisseur (`anthropic:`, `openai:`, `google:`…), clés depuis l'environnement. |
| `AgentFactory` | Un agent par place : `LlmAgent` ou `RandomAgent` (« random »). |
| `LineupGenerator` | Tire joueurs, modèles, personnalités et mémoire de chaque partie. |
| `MatchStore` | Lecture et écriture des parties, statistiques du classement. |
| `BudgetGuard`, `BudgetLimitsService` | Dépense du jour et du mois, plafonds réglables. |
| `RosterService` | Modèles en jeu et leurs poids, réglables. |
| `ModelProbe` | Vérifie qu'un modèle répond avant de lui confier une place. |
| `ModelLister` | Liste les modèles proposés par un fournisseur (admin). |
| `ArenaMetrics` | Compteurs de supervision et signes de vie pour `/health`. |
| `ArenaOrchestrator` | Planifie, joue, reprend et enregistre les parties ; recalcule les indicateurs. |
| `EvalService`, `EvalScheduler` | Scénarios figés : création, supervision, exécutions manuelles ou hebdomadaires. |
| `ReportService`, `ReportScheduler` | Rapports hebdo, mensuels et à la demande. |
| `BroadcastSettings`, `ChannelState`, `ChannelBroadcaster` | La chaîne : quelle partie est à l'antenne, au rythme de lecture (`TimelinePacer`, `MatchTimeline`). |
| `IChannelPublisher`, `SignalRChannelPublisher`, `ChannelHub` | Poussent la chaîne aux navigateurs (`/hubs/channel`). |
| `BettingSettings`, `TwitchSettings`, `TwitchConnection`, `IBettingPlatform`, `BettingService`, `IChannelObserver` | Paris : prédictions Twitch ouvertes et réglées avec le délai de la vidéo (`TwitchBettingPlatform`). |

### Données (tables, `ArenaDbContext`)

| Table | Contenu |
|---|---|
| `Matches` | Une partie : configuration, statut, résultat, coût, version du code. |
| `Seats` | Une place : modèle, profil, rôle, victoire, coût, indicateurs (`BehaviorJson`). |
| `Actions` | Chaque décision : coup, pensée, erreurs, tokens, durée. |
| `Events` | Chaque événement du moteur. |
| `Settings` | Réglages modifiés depuis l'administration (roster, budget, Twitch, évaluations, rapports). |
| `Scenarios` | Décisions figées et leur réponse attendue. |
| `EvalRuns`, `EvalTrials` | Exécutions de la batterie et chaque réponse notée. |
| `Versions` | Les commits vus en production. |
| `Reports` | Les rapports, figés. |

### API

Déclarée dans `ArenaApi` (et `Program.cs` du serveur). `ArenaHealthCheck` répond à `/health` ; `ExtensionCors` autorise l'extension Twitch à lire l'API.

Publique (lecture seule, limitée en débit) :

| Route | Rôle |
|---|---|
| `/api/channel` | Ce que montre la chaîne. |
| `/api/matches` | Parties récentes, et leur chronologie pour les replays. |
| `/api/stats` | Classement, victoires par rôle, indicateurs. |
| `/api/behavior` | Les décisions derrière un indicateur. |
| `/hubs/channel` | La chaîne en temps réel (SignalR). |
| `/health` | État du serveur, du générateur et de la chaîne. |
| `/twitch/callback` | Retour de Twitch après connexion du compte. |

Administration (en-tête `X-Admin-Token`) :

| Route | Rôle |
|---|---|
| `/api/admin/status`, `/api/admin/setup` | Tableau de bord, réglages d'une nouvelle partie. |
| `/api/admin/matches` | Demander, retirer, arrêter, reprendre une partie. |
| `/api/admin/skip` | Passer la partie à l'antenne. |
| `/api/admin/roster`, `/api/admin/models` | Modèles en jeu, modèles proposés par un fournisseur. |
| `/api/admin/budget` | Plafonds de dépense. |
| `/api/admin/betting`, `/api/admin/twitch` | Paris et connexion du compte Twitch. |
| `/api/admin/scenarios` | Scénarios figés : création, supervision, prompt exact. |
| `/api/admin/evals` | Exécutions de la batterie, résultats, réglages. |
| `/api/admin/reports` | Rapports : liste, génération, réglages. |

### Site (`web/`)

| Page | Route | Rôle |
|---|---|---|
| `Live.tsx` | `#/` | Le direct. |
| `Lists.tsx` | `#/schedule`, `#/replays`, `#/ranking`, `#/behavior/{indicateur}` | Programmation, replays, classement, décisions derrière un indicateur. |
| `Replay.tsx` | `#/replay/{id}` | Un replay, éventuellement ouvert à une décision. |
| `Stream.tsx` | `#/stream` | La scène 16:9 filmée par le streamer. |
| `Admin.tsx` | `#/admin` | Administration : direct, modèles, budget, évaluations, rapports, paris. |
| `AdminEvals.tsx` | onglet « Évaluations » | Scénarios et exécutions. |
| `AdminReports.tsx` | onglet « Rapports », `#/report/{id}` | Rapports et leur infographie. |

Extension Twitch : `web/src/extension/` (voir `docs/twitch-extension.md`).

### Documentation

- `README.md` : installation, commandes, déploiement.
- `docs/evaluations.md` : feuille de route des évaluations, indicateurs, scénarios, rapports.
- `docs/twitch-extension.md` : l'extension Twitch.
