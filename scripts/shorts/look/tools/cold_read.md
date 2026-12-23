# Relecture à froid

Demandée par le propriétaire (23/12/2026), avant **chaque** short, avant d'enregistrer les voix.

1. `STORY=<n> VOICES_DIR=<voix factices ou réelles> python3 tools/script.py > <dossier>/<n>.txt` : ce qu'on voit et ce qu'on entend, plan par plan.
2. Un sous-agent neuf (outil `Agent`, sur l'abonnement), qui n'a lu ni le code ni les règles. Quatre scripts au plus par lecteur ; jamais le même lecteur pour la version corrigée.
3. Garder si clarté ≥ 8 et amusement ≥ 7. Sinon corriger et refaire lire par un autre. Après deux essais, abandonner l'histoire et le dire.
4. Vérifier dans la partie chaque correction proposée : le lecteur ne connaît pas les faits.

## Consigne à donner

> You are a test viewer. You scroll YouTube Shorts. You have NEVER played Werewolf/Mafia; you vaguely know ChatGPT, Claude, Gemini, DeepSeek and Mistral are AI chatbots. English is your second language. You hear each video once, at normal speed, half distracted.
> Read ONLY the files in <dossier> (one per short video: what is on SCREEN, what is SAID). No other file, no web. Judge each as if it were the first you ever see.
> For each video: 1. RETELL in 2 sentences what you understood ("I guess" where you guess). 2. LOST AT: only moments that really lose you, with the exact phrase and why. 3. Surprise or laugh: which moment, or "so what?". 4. Scores: clarity /10, fun /10. 5. Only if clarity is under 8: the smallest change of the narrator's words that would fix it (lines of the players in quotes are real and cannot be changed, only dropped). Do not add new facts.
> Be honest and harsh, but do not invent problems. Under 600 words.

## Ce que les premières lectures ont appris

- Dire la règle en une phrase : « Some players are secret werewolves. Every day, the village votes one player out. »
- Un seul rôle spécial par histoire, dit par son pouvoir (« it can listen to them »). Pas de maire, de Sorcière ou d'Ancien s'ils ne servent pas à la chute.
- Un seul joueur par nom d'IA. Les autres ont une étiquette de fonction : `mistral:the accuser`, `gemini:another player` ; le conteur dit « the Doctor », « the one it accused ».
- Pas de « it », « he », « this one » quand deux personnages sont en jeu : répéter le nom.
- Une phrase, une idée. Cent mots environ, répliques comprises.
- Après la réplique drôle, une réaction très courte du conteur (« It's a werewolf, too! », « Oops. Two names. »).
- Dire à voix haute qui est éliminé : l'image seule ne suffit pas.
- Garder la vérité pour la fin quand c'est elle qui surprend.
- Un passage que chaque lecteur trouve flou malgré les corrections : le couper et prendre une autre réplique qui se comprend seule, plutôt que de le réécrire encore.
- Une chute qui explique le geste d'un joueur (« wrong reason ») : vérifier ses pensées dans la partie, pas seulement ses paroles.
