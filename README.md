# AI Arena

Plateforme où des IA s'affrontent en continu à des jeux de bluff et de déduction.
État actuel : **Phase 5 — lancement** (la chaîne de parties de Loup-garou entre IA se déploie sur un VPS avec Docker Compose, ou sur Azure ; le déploiement n'a pas encore été exécuté).

## Structure

La carte des fonctionnalités, avec ses schémas, est dans [docs/architecture.md](docs/architecture.md) ; un test vérifie qu'elle cite chaque service, table, route et page.

```
src/
  AiArena.Core/        Contrats indépendants du jeu
    Games/             GameConfiguration, GameAction, DecisionRequest, GameEvent, GameResult, IGameEngine, IGameDefinition
    Agents/            IAgent, DecisionContext, AgentDecision, ModelUsage, RandomAgent (agent simulé)
      Llm/             LlmAgent, IChatModel, IGamePrompter, AgentReply (JSON), AgentProfile (langue, personnalité, mémoire)
    Matches/           MatchRunner (retries, timeouts, fallback), MatchRecord, MatchReplayer, ArenaJson
    Randomness/        DeterministicRandom (SplitMix64, stable entre versions de .NET)
  AiArena.Games/
    Werewolf/          Règles du Loup-garou (WerewolfEngine, options, rôles, événements) et WerewolfPrompter
  AiArena.Providers/   Adaptateurs de modèles : Anthropic (SDK officiel), OpenAI-compatible et Gemini (HTTP), PricingCatalog, ChatModelFactory
  AiArena.Orchestration/  Orchestrateur : planification, budgets, reprise, persistance EF Core (SQLite ou PostgreSQL), statistiques
  AiArena.Orchestrator/   Hôte console de l'orchestrateur (commandes run et status, appsettings.json)
  AiArena.Server/      Serveur spectateur ASP.NET Core : diffusion SignalR, API, sert l'application web (wwwroot)
  AiArena.Simulator/   Console : joue des parties simulées, affiche la transcription, écrit le replay JSON
web/                   Application React (Vite, TypeScript) : direct, replays, programmation, classement
deploy/                VPS : docker-compose.prod.yml (serveur, PostgreSQL, sauvegardes), setup-vps.sh, .env.example
infra/                 Variante Azure : main.bicep et joueurs déployés (roster.json)
scripts/               deploy-vps.ps1 (VPS) et deploy.ps1 (Azure)
tests/
  AiArena.Core.Tests/
  AiArena.Games.Tests/
  AiArena.Providers.Tests/   (faux HttpMessageHandler : aucun appel réseau)
  AiArena.Orchestration.Tests/   (SQLite en mémoire)
```

## Principes

- **Le moteur n'appelle jamais d'IA.** Il expose les décisions attendues (`PendingDecisions`), valide et applique les actions, et émet des événements.
- **Tout est événement.** Chaque fait produit un `GameEvent` structuré, avec sa visibilité : `Public`, `Restricted` (audience précise) ou `Omniscient` (spectateurs uniquement). Les textes ne sont pas localisés dans le moteur : l'interface rend les événements dans la langue du spectateur.
- **Déterminisme.** Le hasard vient uniquement de la seed de la configuration. Rejouer les actions enregistrées reproduit exactement les mêmes événements (`MatchReplayer.Verify`). Une partie générée une fois peut être rediffusée sans nouvel appel aux IA.
- **Décisions simultanées.** Plusieurs décisions en attente = choix simultanés (vote, actions de nuit, joueurs qui se réveillent au même instant) : chaque agent reçoit le même état, les résultats sont révélés ensemble.
- **Options d'action.** Chaque `DecisionRequest` liste les coups permis (`ActionOption` : type, cibles valides, texte requis/optionnel/interdit, plage de `Amount`), ce qui servira directement à construire les prompts.
- **Temps simulé.** Le moteur avance une horloge virtuelle (simulation à événements discrets). Chaque `GameEvent` porte son instant virtuel (`TimeMs`) et chaque décision de discussion reçoit un `PhaseClock` (temps écoulé, durée). La latence réelle des modèles n'avance jamais l'horloge : un modèle rapide ne parle pas plus qu'un modèle lent. La diffusion rejoue les événements au rythme de `TimeMs`.
- **Robustesse.** `MatchRunner` impose un timeout par décision, renvoie l'erreur à l'agent pour qu'il corrige, puis applique l'action de repli du moteur après N tentatives.

## Loup-garou : règles implémentées

- 5 à 12 joueurs. Par défaut : `max(1, joueurs/4)` loups, une Voyante, un Docteur à partir de 6 joueurs.
- Nuit : discussion libre privée entre loups (s'ils sont plusieurs), puis en simultané vote des loups, inspection de la Voyante, protection du Docteur. Égalité des loups : départage aléatoire.
- Jour : annonce de la mort (rôle révélé par défaut), discussion libre publique, vote simultané. Égalité : personne n'est éliminé.
- Discussion libre, sur l'horloge virtuelle. Quand un joueur décide à l'instant t, il voit tous les messages publiés jusqu'à t et choisit :
  - `speak` : il écrit un message, qui apparaît après un temps de frappe (`typingBaseMs` + longueur × `typingMsPerChar`). Une réponse courte peut donc devancer un long plaidoyer. Reprendre la parole annule `ready`.
  - `wait` avec `Amount` = N secondes : il se tait pendant N secondes, quoi qu'il se passe.
  - `wait` sans `Amount` : il écoute et sera réveillé au prochain message d'un autre joueur.
  - `ready` : il est prêt à passer au vote, avec un dernier mot optionnel, et continue d'écouter.
- Option `veilleur` : le jour, un seul joueur parle à la fois. Le [Veilleur](deploy/veilleur/README.md) mesure l'envie de parler de chacun à partir de 44 signaux ; le plus motivé est interrogé, et parle ou passe. S'il ne répond pas, le débat suit les règles ci-dessus.
- Fin de discussion : tout le monde est prêt (`all_ready`), plus personne n'a rien à dire (`silence`), ou la durée est écoulée (`time_up`). Un message encore en cours de frappe à la fin est perdu ; seuls les spectateurs le voient (`message_interrupted`).
- Les autres étapes prennent aussi du temps virtuel (actions de nuit, vote, annonces), pour donner des pauses naturelles à la diffusion.
- Victoire du village si plus aucun loup ; des loups s'ils sont au moins aussi nombreux que les autres ; nul après `maxDays` jours.
- Options (`GameConfiguration.Options`) : `werewolves`, `seer`, `doctor`, `discussionSeconds` (240), `wolfChatSeconds` (60), `typingBaseMs` (1000), `typingMsPerChar` (50), `maxWaitSeconds` (60), `maxSpeechLength`, `maxDays`, `revealRoleOnDeath`.

## Agents LLM (Phase 2)

- `LlmAgent` transforme un `DecisionContext` en requête `ChatRequest` : prompt système stable (règles, rôle, personnalité, langue, format de réponse), historique découpé en segments par phase, puis l'instruction du moment (joueurs vivants, actions permises avec leurs cibles, horloge, erreur précédente).
- **Cache de prompt.** Le prompt système et les segments terminés ne changent jamais d'un appel à l'autre ; seul le dernier segment grandit. Anthropic reçoit des points de cache explicites, OpenAI, DeepSeek et Gemini cachent ce préfixe automatiquement.
- **Réponse JSON** : `{"thought", "action", "target", "text", "amount"}`. Anthropic la contraint par schéma ; les autres en mode JSON. Le parsing tolère les blocs de code, les noms à la place des numéros et les nombres écrits en texte. Une réponse inexploitable ou un refus repart vers l'agent avec l'erreur, puis l'action de repli s'applique.
- **Pensées.** `thought` est enregistré dans le replay (`RecordedAction.Thought`) pour les spectateurs, jamais montré aux autres joueurs.
- **Anti-manipulation.** Les messages des joueurs sont nettoyés (retours à la ligne, guillemets) avant d'entrer dans le prompt : un joueur ne peut pas imiter une annonce du jeu. Le moteur valide toute action, quoi que le modèle réponde.
- **Mémoire** : `full` (toute la partie), `none` (manche en cours), `window:N` (N derniers événements). La Voyante garde toujours ses visions.
- **Personnalités** : `neutral`, `aggressive`, `cautious`, `deceptive`, `talkative`, `quiet`, ou un texte libre.
- **Coûts.** Chaque appel rapporte ses tokens (entrée, sortie, cache lu, cache écrit) et son coût. `MatchRunnerOptions.MaxCostUsd` arrête la partie quand le budget est dépassé (`MatchBudgetExceededException`, dépassement maximal : un lot de décisions simultanées). Seuls les prix Anthropic sont intégrés ; les autres se déclarent dans un fichier JSON (`--pricing`), sinon le coût de ces appels est signalé comme inconnu.

## Orchestration (Phase 3)

- **Boucle.** À chaque cycle : reprendre une partie interrompue s'il y en a une, compléter la file des prochaines parties (`QueueSize`), vérifier le budget, jouer la suivante.
- **Configurations aléatoires.** `LineupGenerator` tire le nombre de joueurs, un modèle par siège (pondéré, répétitions permises) et la langue de la partie. Une part des parties (`RankedShare`) est **classée** : personnalité neutre et mémoire complète pour tous, pour des résultats comparables. Les autres sont **libres** : personnalité et mémoire tirées par siège. Le tirage ne dépend que des réglages, de la seed du planning et du numéro de partie.
- **Sauvegarde.** Chaque lot de décisions est enregistré dans une transaction avec ses événements, dès qu'il est joué : actions (pensée, erreurs, coût), événements et coûts par siège. Une partie terminée se recharge en `MatchRecord` (`MatchStore.LoadRecordAsync`) et son replay est vérifié.
- **Reprise après incident.** Une partie restée `Running` (arrêt, plantage, erreur) est reprise au démarrage suivant : les actions sauvegardées sont rejouées (le moteur est déterministe), puis la partie continue. Au plus le lot en cours est perdu. Après `MaxResumes` reprises, ou si les règles ont changé et que les actions ne se rejouent plus, la partie est marquée `Failed`.
- **Budget.** Plafonds mensuel, journalier et par partie, calculés depuis la base (survivent aux redémarrages). Une partie ne démarre que s'il reste au moins le plafond par partie : les limites ne sont jamais dépassées de plus d'un lot. Une partie qui atteint son plafond est arrêtée (`Aborted`). Alertes dans les logs à 50, 80 et 100 %. Les modèles sans prix connu sont refusés (`AllowUnpricedModels`). Les parties entièrement simulées ne coûtent rien et ne sont jamais bloquées. Configurez aussi une limite de dépense chez chaque fournisseur : ces plafonds sont une seconde ligne de défense.
- **Statistiques.** `status` affiche le taux de victoire par modèle (classées / toutes) et par rôle.
- **Base.** SQLite par défaut (`arena.db` dans le dossier courant), PostgreSQL via `Database:Provider`. Le schéma est créé au démarrage (`EnsureCreated`) ; il n'y a pas encore de migrations : supprimez la base de développement quand le modèle change. Un seul orchestrateur doit écrire dans une base (une chaîne).
## Interface spectateur (Phase 4)

- **Diffusion séparée de la génération.** `ChannelBroadcaster` ne lit que des parties terminées et sauvegardées. Il les diffuse au rythme de leur temps virtuel (`Broadcast:Speed`, silences plafonnés à `MaxGap`), dans l'ordre, puis rediffuse les anciennes quand rien de neuf n'est prêt (`ReplayWhenIdle`). L'orchestrateur garde au plus `Arena:MaxBufferedMatches` parties d'avance : il ne dépense pas pour des parties que personne ne verra avant longtemps.
- **SignalR** (`/hubs/channel`, lecture seule) : `snapshot` à la connexion (ce qui a déjà été montré de la partie en cours), puis `matchStarted`, `items`, `matchEnded`. L'en-tête d'une partie en direct ne contient ni rôles ni résultat : rien n'est gâché.
- **Timeline.** `TimelineBuilder` rejoue la partie et place chaque décision juste après les événements que son joueur avait vus. Les pensées des joueurs apparaissent ainsi au bon moment pour les spectateurs.
- **API** (lecture seule) : `GET /api/channel` (à l'antenne, à suivre, derniers résultats, budget), `/api/matches`, `/api/matches/{id}/timeline`, `/api/stats?ranked=&language=&memory=&personality=&days=`.
- **Pages** : Direct (table animée, bulles, votes, morts, fil de discussion), Replays (lecture, pause, vitesse, navigation par nuit et jour, résultat), Programmation, Classement (taux de victoire par modèle et par rôle, filtres). Le bouton **Informations cachées** montre les rôles, la discussion des loups, les actions de nuit et les pensées des joueurs.
## Diffuser sur Twitch

La page `#/stream` (lien **Mode stream** dans le menu) est une scène 1920×1080 prévue pour être capturée par OBS :

- table en grand, bulles lisibles sur téléphone, compte à rebours du débat, fil de la partie à droite ;
- cartes plein cadre à chaque nuit, jour et mort, avec le rôle révélé ; décompte des votes en direct ;
- écran de fin avec les rôles, les modèles et les gagnants, puis la partie suivante ; écran d'attente quand rien n'est à l'antenne ;
- bandeau du bas : parties à suivre et classement des modèles ;
- par défaut, les spectateurs voient les rôles et les pensées des joueurs (bulles violettes) : ils savent qui ment. `#/stream?hidden=0` les cache.

Dans OBS : **Sources**, **+**, **Navigateur**, URL `https://<domaine>/#/stream`, largeur 1920, hauteur 1080. Régler la sortie vidéo en 1920×1080, puis **Paramètres**, **Stream**, service Twitch, et relier le compte. La scène se met à l'échelle si la fenêtre n'a pas cette taille. Le son n'est pas géré par la page : ajouter une musique d'ambiance dans OBS si besoin.

### Diffuser depuis le VPS, sans OBS

Le service `streamer` (`deploy/streamer`) ouvre `#/stream` dans un Chromium sans écran, filme cet écran avec ffmpeg (720p, 15 i/s, 2 500 kb/s, préréglage x264 `superfast`, piste son muette) et l'envoie à Twitch. Il redémarre seul s'il s'arrête, et toutes les 12 heures pour repartir d'un navigateur propre.

1. Twitch, **Tableau de bord**, **Paramètres**, **Stream** : copier la **clé de stream principale**. Ne jamais la coller dans un chat ni dans un fichier envoyé.
2. Sur le VPS, dans `/opt/ai-arena/deploy/.env`, ajouter `TWITCH_STREAM_KEY=<la clé>` et `COMPOSE_PROFILES=stream`.
3. Lancer `docker compose -f deploy/docker-compose.prod.yml up -d` depuis `/opt/ai-arena` (ou redéployer).
4. Suivre : `docker compose -f deploy/docker-compose.prod.yml logs -f streamer`. Arrêter : `docker compose -f deploy/docker-compose.prod.yml stop streamer`.

**Langues.** `ARENA_LANGUAGE_0` (et `ARENA_LANGUAGE_1`…) dans `deploy/.env` : langues des joueurs, une tirée par partie ; la première est aussi celle du site et de la chaîne, qui ne rediffuse que des parties dans ses langues. Le site a un bouton FR / EN (choix gardé dans le navigateur). Le stream s'affiche dans la langue de la partie à l'antenne ; `#/stream?lang=en` la fixe. Ajouter une langue au site : un dictionnaire dans `web/src/i18n.ts`. Le formulaire de partie de l'admin permet de choisir la langue d'une partie.

**Son.** La page `#/stream` joue une musique (nuit, jour, entracte) et des bruitages (nuit, aube, pouvoirs, votes, morts, victoire). Le streamer les capte sur une carte son virtuelle (PulseAudio). Tout est composé par [make.py](scripts/stream-sound/make.py), sans enregistrement ni échantillon : aucun droit d'auteur. Les volumes se règlent dans l'administration, onglet Twitch (0 coupe le son) ; `#/stream?sound=0` rend la page muette.

Par défaut, il diffuse la chaîne de prd. `STREAM_URL=http://app-uat:8080/#/stream` diffuse celle d'uat (parties simulées en continu). `STREAM_WIDTH`, `STREAM_HEIGHT`, `STREAM_FPS` et `STREAM_BITRATE` changent l'image (1080p : `STREAM_BITRATE=4500k` et plus de processeur). Une scène de jeu de plateau n'a pas besoin de plus de 15 i/s, et le VPS reste ainsi sous la limite d'usage processeur de l'hébergeur (à 30 i/s, Hostinger bridait le processeur).
## Commandes

```powershell
dotnet test
```

Parties simulées (aucun appel d'API) :

```powershell
dotnet build; dotnet src/AiArena.Simulator/bin/Debug/net10.0/AiArena.Simulator.dll --players 8 --seed 42 --games 1000
```

Voir le prompt d'un joueur sans appeler de modèle :

```powershell
dotnet src/AiArena.Simulator/bin/Debug/net10.0/AiArena.Simulator.dll --players 8 --seed 42 --show-prompt
```

Partie avec de vrais modèles (payante) : un modèle par siège, les sièges non précisés jouent au hasard.

```powershell
dotnet src/AiArena.Simulator/bin/Debug/net10.0/AiArena.Simulator.dll --players 6 --seats anthropic:claude-haiku-5-5,anthropic:claude-haiku-5-5,anthropic:claude-sonnet-5-5 --personality deceptive,cautious,neutral --max-cost 0.50
```

Options : `--players`, `--seed`, `--games`, `--seats` (`random` ou `fournisseur:modèle[@effort]`), `--lang` (fr), `--personality`, `--memory` (`full`, `none`, `window:N`), `--max-cost` (USD par partie), `--pricing prix.json`, `--discussion` (secondes virtuelles), `--show-prompt`.

Clés d'API, lues uniquement dans l'environnement :

- Anthropic : `ant auth login` (connexion par navigateur à la Console Claude), ou `ANTHROPIC_API_KEY`.
- OpenAI : `OPENAI_API_KEY` ; Gemini : `GEMINI_API_KEY` ; DeepSeek : `DEEPSEEK_API_KEY` ; OpenRouter : `OPENROUTER_API_KEY`.

Format de `--pricing` (USD par million de tokens) :

```json
{ "nom-du-modele": { "inputPerMTok": 1.0, "outputPerMTok": 4.0, "cacheReadPerMTok": 0.1 } }
```

La première partie est affichée en vue omnisciente et son replay est écrit dans `replays/`.
Orchestrateur (réglages dans `src/AiArena.Orchestrator/appsettings.json`, surchargeables en ligne de commande ou par variables d'environnement `Arena__...`). Par défaut, le roster ne contient que des agents simulés : aucun coût.

```powershell
dotnet build; dotnet src/AiArena.Orchestrator/bin/Debug/net10.0/AiArena.Orchestrator.dll run --Arena:StopAfterMatches 5
```

```powershell
dotnet src/AiArena.Orchestrator/bin/Debug/net10.0/AiArena.Orchestrator.dll status
```

Serveur spectateur (génère aussi les parties, sauf `--Arena:HostOrchestrator false`) puis ouvrir http://localhost:5080 :

```powershell
cd web; npm install; npm run build; cd ..; dotnet build; dotnet src/AiArena.Server/bin/Debug/net10.0/AiArena.Server.dll
```

Développement du frontend avec rechargement à chaud (le serveur .NET doit tourner) : `cd web; npm run dev`, puis http://localhost:5173.

Ajouter des modèles payants dans `Arena:Roster`, par exemple `{ "Model": "anthropic:claude-haiku-5-5", "Weight": 2 }`, puis ajuster `Arena:Budget`. PostgreSQL local : `docker compose up -d`, puis `--Database:Provider postgres --ConnectionStrings:Arena "Host=localhost;Database=arena;Username=arena;Password=arena"`.


## Déploiement (Phase 5)

### VPS (Hostinger ou autre), recommandé

Un VPS Ubuntu 24.04 (2 vCPU, 8 Go, par exemple Hostinger KVM 2) fait tout tourner avec Docker Compose ([deploy/docker-compose.prod.yml](deploy/docker-compose.prod.yml)) :

- **app** : le serveur (génération des parties, chaîne, site), joignable seulement depuis le VPS (`127.0.0.1:8080`).
- **db** : PostgreSQL 17, non exposé. Le schéma est versionné par les migrations EF Core, appliquées au démarrage.
- **HTTPS** : hors de ce projet. La vitrine du VPS (`/opt/vitrine`, un Caddy) tient les ports 80, 443 et 8081, gère les certificats et envoie les visites à `app-prd:8080` et `app-uat:8080` par le réseau Docker `vitrine-arena`. Elle sert aussi `deploy-status/deploy-status.json` à l'adresse `/deploy-status.json`. Les adresses du site se règlent dans `/opt/vitrine/sites/arena.caddy`. Ainsi, déployer AI Arena ne touche pas les autres projets du VPS, et inversement.
- **backup** : un dump compressé par jour dans `/opt/ai-arena/backups`, gardé 14 jours. Copier aussi ces fichiers hors du VPS (ou activer les snapshots de l'hébergeur) : une sauvegarde sur le même disque ne survit pas à la perte du VPS.

`setup-vps.sh` installe aussi un chien de garde : il interroge `/health` chaque minute et redémarre le serveur après 3 échecs de suite. `/health` échoue si la base ne répond pas, si le générateur n'a donné aucun signe de vie depuis 20 minutes, ou la chaîne depuis 3 minutes. La partie interrompue reprend au redémarrage. Pour être prévenu d'une panne, ajouter un service de surveillance externe sur `https://<domaine>/health`.

**Mise en place**, dans cet ordre :

1. Créer un enregistrement DNS A du domaine vers l'adresse IP du VPS.
2. Préparer le VPS, une seule fois (Docker, pare-feu, mises à jour de sécurité automatiques, chien de garde) :

   ```powershell
   scp deploy/setup-vps.sh root@IP_DU_VPS:/tmp/; ssh root@IP_DU_VPS "bash /tmp/setup-vps.sh"
   ```

3. Envoyer le code une première fois ; le script s'arrête car `deploy/.env` manque :

   ```powershell
   ./scripts/deploy-vps.ps1 -Server root@IP_DU_VPS
   ```

4. Sur le VPS, créer `/opt/ai-arena/deploy/.env` à partir de `deploy/.env.example` : domaine, mot de passe PostgreSQL (`openssl rand -base64 32`), budgets, joueurs, clé Anthropic si besoin. Ce fichier ne quitte jamais le VPS.
5. Relancer `./scripts/deploy-vps.ps1 -Server root@IP_DU_VPS`. Le script construit l'image sur le VPS, redémarre les services et attend que `/health` réponde.

Chaque nouvelle version se déploie avec la même commande ; la base, les sauvegardes et les certificats sont conservés. Journaux : `docker compose -f deploy/docker-compose.prod.yml logs -f app` dans `/opt/ai-arena`. Restaurer une sauvegarde (remplace toute la base) : arrêter le serveur (`docker compose -f deploy/docker-compose.prod.yml stop app`), recréer la base (`... exec db dropdb -U arena arena`, puis `... exec db createdb -U arena arena`), charger le dump (`gunzip -c backups/arena-AAAA-MM-JJ.sql.gz | docker compose -f deploy/docker-compose.prod.yml exec -T db psql -U arena -d arena`), puis `... start app`.

**Déployer par git** (la façon normale) : le workflow [deploy.yml](.github/workflows/deploy.yml) lance les tests, puis dépose une demande sur la branche `deploy`. Le VPS lit cette branche chaque minute ([pull-deploy.sh](deploy/pull-deploy.sh)), prend le code, construit les images pendant que la chaîne tourne, puis redémarre quand aucune partie n'est à l'antenne (la pause entre deux parties), au plus tard après `max_wait_minutes` (120). L'option `force` redémarre tout de suite. On le lance dans GitHub, **Actions**, **Deploy to the VPS**, **Run workflow**, ou par l'API.

Personne ne se connecte au VPS : il lit le dépôt public et publie son avancement sur `/deploy-status.json`, que le workflow suit (adresse du site : variable de dépôt `SITE_URL`). `deploy/.env` reste sur le VPS. `setup-vps.sh` installe ce mécanisme ; journal sur le VPS : `journalctl -u ai-arena-deploy`. `deploy-vps.ps1`, par SSH, ne sert qu'à la première mise en place ou en secours.

**Joueurs.** Par défaut, seulement des joueurs simulés : aucun coût de modèle. Pour ajouter un modèle, dans `.env` : `ARENA_ROSTER_1_MODEL=anthropic:claude-haiku-5-5`, `ARENA_ROSTER_1_WEIGHT=2`, `ARENA_ROSTER_1_ENABLED=true`, `ANTHROPIC_API_KEY=...`, puis redéployer. L'arène plafonne les dépenses de modèles (`ARENA_MONTHLY_USD`, `ARENA_DAILY_USD`, `ARENA_MAX_PER_MATCH_USD`).

### Azure (variante gérée, plus chère)

[infra/main.bicep](infra/main.bicep) et [scripts/deploy.ps1](scripts/deploy.ps1) déploient la même application sur App Service B1, PostgreSQL Flexible Server, Key Vault et Application Insights, avec alertes de santé et budget Azure : `./scripts/deploy.ps1 -ResourceGroup rg-ai-arena -AlertEmail vous@example.com`. Plus de services gérés, aucune administration de serveur, environ deux fois le prix d'un VPS.

Dans les deux cas : API publique en lecture seule, limitée à 120 requêtes par minute et par visiteur ; métriques `AiArena` (`arena.matches`, `arena.cost`, `arena.decisions`, `arena.fallbacks`, `arena.match.duration`, `arena.broadcasts`) envoyées à Application Insights si `APPLICATIONINSIGHTS_CONNECTION_STRING` est défini.

**Image Docker seule** : `docker build -t ai-arena .`, puis la lancer avec `Database__Provider=postgres` et `ConnectionStrings__Arena`.
**Nouvelle migration** après un changement du modèle de données :

```powershell
dotnet tool restore; dotnet tool run dotnet-ef migrations add NomDuChangement --project src/AiArena.Orchestration --output-dir Persistence/Migrations
```

## Suite

Après le Loup-garou, le plan prévoit Perudo et Coup.
