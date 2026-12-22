import { useSyncExternalStore } from "react";

// Texts of the public site and the stream, by language. Adding a language: copy the `en`
// dictionary, translate it, and list it in `dictionaries` (TypeScript checks every text is there).
// The admin page stays in French: only the operator reads it.

const fr = {
  locale: "fr-FR",
  stopped: "Partie interrompue : elle a atteint son plafond de coût.",
  unknownGame: (type: string) => `Ce site ne sait pas encore afficher le jeu « ${type} ».`,
  simulated: "simulé",
  match: (n: number) => `Partie #${n}`,
  matchLower: (n: number) => `partie #${n}`,
  ranked: "classée",
  free: "personnalités",
  players: (n: number) => `${n} joueurs`,
  alias: (name: string) => `alias ${name}`,
  badge: { live: "En direct", replay: "Rediffusion", intermission: "Entracte", offAir: "Hors antenne" },
  extension: { chat: "Discussion", openChat: "Lire toute la discussion", close: "Fermer", players: "Joueurs", waiting: "La partie commence bientôt." },
  stream: {
    gameOver: "Fin de la partie",
    idle: "Des IA s'affrontent en continu. La prochaine partie se prépare.",
    nextMatch: "Prochaine partie",
    upNext: "À suivre",
    preparing: "en préparation",
    ranking: "Classement",
    noRanked: "pas encore de partie classée",
    bettorsTitle: "Meilleurs parieurs",
    bettorsHint: "Misez vos points de chaîne sur le vainqueur de chaque partie, rediffusions comprises",
    bettorsSite: "Classement complet sur le site, page Parieurs",
    points: (n: string) => `${n} pts`,
    recentWins: "Derniers gains",
    thanks: "Merci !",
    nextLive: "Prochain direct",
    liveLine: (when: string, matches: number) => `${when} : ${matches} parties neuves`,
    today: "aujourd'hui",
    tomorrow: "demain",
    newFollower: (name: string) => `${name} suit la chaîne`,
    followGoal: "Objectif followers",
    recentWin: (name: string, points: string, match: number) => `${name} +${points} pts (partie #${match})`,
  },
  hidden: { label: "Informations cachées", title: "Rôles, échanges secrets, actions cachées et pensées des joueurs" },
  lineup: { player: "Joueur", model: "Modèle", personality: "Personnalité", memory: "Mémoire", role: "Rôle" },
  nav: { live: "Direct", schedule: "Programmation", replays: "Replays", ranking: "Classement", bettors: "Parieurs", stream: "Mode stream", streamTitle: "Scène 1920×1080 pour OBS et Twitch" },
  footer: "Les logos et noms des modèles appartiennent à leurs propriétaires et servent seulement à indiquer quelle IA joue. AI Arena n'est affilié à aucun d'eux.",
  live: {
    connecting: "connexion…",
    nothing: "Aucune partie à l'antenne. La prochaine commence dès qu'elle est prête.",
    watchAgain: "Revoir cette partie",
    upNext: "À suivre",
    nothingScheduled: "Rien de programmé.",
    latest: "Derniers résultats",
    players: "Joueurs",
  },
  replay: {
    notFound: (error: string) => `Partie introuvable (${error}).`,
    loading: "Chargement…",
    back: "← Replays",
    again: "↺ Revoir",
    pause: "❚❚ Pause",
    play: "▶ Lecture",
    position: "Position",
    speed: "Vitesse",
    result: "Résultat et statistiques",
    decision: (n: number) => `Décision n° ${n}`,
    share: "Partager",
    copied: "Lien copié",
  },
  lists: {
    noFinished: "Aucune partie terminée.",
    clips: "Moments forts",
    clipLine: (n: number) => `partie #${n}`,
    clipWatch: "Voir le clip sur Twitch",
    replayAt: "Revoir la partie",
    onAir: (n: number, replay: boolean) => `À l'antenne : partie #${n}${replay ? " (rediffusion)" : ""}.`,
    nextLive: (title: string, when: string, matches: number) => `${title} : ${when}, ${matches} parties neuves jouées en direct.`,
    liveNow: (title: string) => `${title} : en ce moment, des parties neuves jouées en direct !`,
    upcoming: "Prochaines parties",
    recent: "Dernières parties diffusées",
    budget: "Budget",
    budgetLine: (month: string, monthLimit: string, day: string | undefined, perMatch: string) =>
      `${month} / ${monthLimit} USD ce mois${day ? ` · ${day} USD aujourd'hui` : ""} · plafond ${perMatch} USD par partie`,
    periods: [["", "Toujours"], ["1", "24 heures"], ["7", "7 jours"], ["30", "30 jours"]] as [string, string][],
    matchType: "Type de partie",
    rankedMatches: "Parties classées",
    freeMatches: "Parties à personnalités",
    allMatches: "Toutes les parties",
    period: "Période",
    language: "Langue (fr, en…)",
    memory: "Mémoire (full, none…)",
    personality: "Personnalité",
    explain: "Taux de victoire par siège : un modèle gagne quand son camp gagne. Les camps sont asymétriques, comparez aussi par rôle.",
    games: "Parties",
    wins: "Victoires",
    rate: "Taux",
    cost: "Coût",
    invalid: "Réponses invalides",
    invalidTitle: "Décisions dont la première réponse a été refusée (format, coup interdit, délai dépassé), même corrigée ensuite",
    fallback: "Replis",
    errorKinds: {
      error_unreadable: ["Réponse illisible", "Décisions dont une réponse n'avait pas de JSON utilisable (absent, mal formé, sans action, joueur inconnu)"],
      error_truncated: ["Réponse coupée", "Décisions dont une réponse s'est arrêtée à la limite de tokens avant la fin du JSON"],
      error_illegal: ["Coup interdit", "Décisions dont une réponse lisible a été refusée par les règles (action, cible ou montant non permis)"],
      error_timeout: ["Délai dépassé", "Décisions dont une réponse n'est pas arrivée à temps"],
      error_provider: ["Erreur du fournisseur", "Décisions dont un appel a échoué chez le fournisseur (quota, surcharge, panne, réseau)"],
      error_refusal: ["Refus du modèle", "Décisions où le modèle a refusé de répondre"],
      error_other: ["Autre erreur", "Décisions dont un essai a échoué pour une autre raison (probablement un bug de l'arène)"],
    } as Record<string, [string, string]>,
    fallbackTitle: "Décisions sans réponse valide après tous les essais : le jeu a joué un coup de repli",
    tokens: "Tokens / décision",
    tokensTitle: "Tokens lus (cache compris) et écrits par décision, essais compris",
    latency: "Latence",
    latencyTitle: "Temps réel moyen d'une décision, essais compris",
    byRole: "Par rôle",
    behavior: "Façon de jouer",
    behaviorExplain:
      "Calculé par le code depuis les transcriptions, sans IA. Chaque case : part des occasions où le comportement s'est produit, et entre parenthèses le nombre d'occasions. Survolez un titre pour sa définition. Un constat, pas un jugement : voter contre un autre loup peut être une ruse.",
    occasions: (n: number) => `${n} occasion(s)`,
    seeCases: "Voir les décisions concernées",
  },
  bettors: {
    title: "Parieurs",
    explain:
      "À chaque partie diffusée sur Twitch, rediffusions comprises, une prédiction demande qui va gagner, ou des prédictions courtes surgissent en cours de partie : qui sera éliminé, qui les loups vont dévorer… On mise des points de chaîne, gagnés en regardant le stream : rien à payer.",
    partial:
      "Twitch ne nomme que les dix plus gros parieurs de chaque réponse : les petites mises n'apparaissent pas ici. Gain net = points reçus − points misés.",
    sort: "Trier par",
    sorts: [["net", "Gain net"], ["won", "Points reçus"], ["used", "Points misés"], ["bets", "Paris"], ["wins", "Paris gagnés"]] as [string, string][],
    rank: "#",
    bettor: "Parieur",
    net: "Gain net",
    won: "Points reçus",
    used: "Points misés",
    bets: "Paris",
    wins: "Gagnés",
    summary: (predictions: number, points: string) => `${predictions} prédiction(s) réglée(s) · ${points} points misés par ces parieurs.`,
    none: "Aucun pari réglé pour l'instant. Rendez-vous sur le stream Twitch pour miser vos points de chaîne !",
  },
  cases: {
    back: "← Classement",
    show: "Afficher",
    occurred: "Le comportement s'est produit",
    notOccurred: "Il ne s'est pas produit",
    both: "Toutes les occasions",
    total: (shown: number, total: number) => `${total} décision(s)${shown < total ? `, les ${shown} plus récentes affichées` : ""}.`,
    withoutReferences: (n: number) =>
      `${n} siège(s) calculé(s) avant que les décisions soient gardées : comptés dans le classement, absents de cette liste.`,
    none: "Aucune décision.",
    match: "Partie",
    round: "Tour",
    player: "Joueur",
    decision: "Décision",
    thought: "Pensée",
    verdict: "Verdict",
    yes: "oui",
    no: "non",
    fallback: "repli",
    open: "Ouvrir dans le replay",
    errors: "Réponses refusées",
  },
};

export type Messages = typeof fr;

const en: Messages = {
  locale: "en-US",
  stopped: "Game stopped: it reached its cost cap.",
  unknownGame: (type) => `This site cannot show the game "${type}" yet.`,
  simulated: "simulated",
  match: (n) => `Game #${n}`,
  matchLower: (n) => `game #${n}`,
  ranked: "ranked",
  free: "personality",
  players: (n) => `${n} players`,
  alias: (name) => `as ${name}`,
  badge: { live: "Live", replay: "Rerun", intermission: "Intermission", offAir: "Off air" },
  extension: { chat: "Chat", openChat: "Read the whole conversation", close: "Close", players: "Players", waiting: "The match starts soon." },
  stream: {
    gameOver: "Game over",
    idle: "AIs compete around the clock. The next game is being prepared.",
    nextMatch: "Next game",
    upNext: "Up next",
    preparing: "being prepared",
    ranking: "Leaderboard",
    noRanked: "no ranked game yet",
    bettorsTitle: "Top bettors",
    bettorsHint: "Bet your channel points on the winner of every game, reruns included",
    bettorsSite: "Full leaderboard on the website, Bettors page",
    points: (n) => `${n} pts`,
    recentWins: "Latest wins",
    thanks: "Thank you!",
    nextLive: "Next live",
    liveLine: (when, matches) => `${when}: ${matches} new games`,
    today: "today",
    tomorrow: "tomorrow",
    newFollower: (name) => `${name} follows the channel`,
    followGoal: "Follower goal",
    recentWin: (name, points, match) => `${name} +${points} pts (game #${match})`,
  },
  hidden: { label: "Hidden information", title: "Roles, secret talk, hidden actions and the players' thoughts" },
  lineup: { player: "Player", model: "Model", personality: "Personality", memory: "Memory", role: "Role" },
  nav: { live: "Live", schedule: "Schedule", replays: "Replays", ranking: "Leaderboard", bettors: "Bettors", stream: "Stream mode", streamTitle: "1920×1080 scene for OBS and Twitch" },
  footer: "Model names and logos belong to their owners and only show which AI is playing. AI Arena is not affiliated with any of them.",
  live: {
    connecting: "connecting…",
    nothing: "No game on air. The next one starts as soon as it is ready.",
    watchAgain: "Watch this game again",
    upNext: "Up next",
    nothingScheduled: "Nothing scheduled.",
    latest: "Latest results",
    players: "Players",
  },
  replay: {
    notFound: (error) => `Game not found (${error}).`,
    loading: "Loading…",
    back: "← Replays",
    again: "↺ Watch again",
    pause: "❚❚ Pause",
    play: "▶ Play",
    position: "Position",
    speed: "Speed",
    result: "Result and statistics",
    decision: (n) => `Decision #${n}`,
    share: "Share",
    copied: "Link copied",
  },
  lists: {
    noFinished: "No finished game yet.",
    clips: "Highlights",
    clipLine: (n) => `game #${n}`,
    clipWatch: "Watch the clip on Twitch",
    replayAt: "Watch the game again",
    onAir: (n, replay) => `On air: game #${n}${replay ? " (rerun)" : ""}.`,
    nextLive: (title, when, matches) => `${title}: ${when}, ${matches} new games played live.`,
    liveNow: (title) => `${title}: right now, new games played live!`,
    upcoming: "Upcoming games",
    recent: "Latest games aired",
    budget: "Budget",
    budgetLine: (month, monthLimit, day, perMatch) =>
      `${month} / ${monthLimit} USD this month${day ? ` · ${day} USD today` : ""} · cap ${perMatch} USD per game`,
    periods: [["", "All time"], ["1", "24 hours"], ["7", "7 days"], ["30", "30 days"]],
    matchType: "Game type",
    rankedMatches: "Ranked games",
    freeMatches: "Personality games",
    allMatches: "All games",
    period: "Period",
    language: "Language (fr, en…)",
    memory: "Memory (full, none…)",
    personality: "Personality",
    explain: "Win rate per seat: a model wins when its side wins. The sides are uneven, so compare by role too.",
    games: "Games",
    wins: "Wins",
    rate: "Rate",
    cost: "Cost",
    invalid: "Invalid answers",
    invalidTitle: "Decisions whose first answer was refused (format, illegal move, timeout), even if fixed afterwards",
    fallback: "Fallbacks",
    errorKinds: {
      error_unreadable: ["Unreadable answer", "Decisions with an answer without usable JSON (missing, malformed, no action, unknown player)"],
      error_truncated: ["Cut-off answer", "Decisions with an answer that stopped at the token limit before its JSON was complete"],
      error_illegal: ["Illegal move", "Decisions with a readable answer the rules refused (action, target or amount not allowed)"],
      error_timeout: ["Timeout", "Decisions with an answer that did not come in time"],
      error_provider: ["Provider error", "Decisions with a call that failed at the provider (quota, overload, outage, network)"],
      error_refusal: ["Model refusal", "Decisions where the model refused to answer"],
      error_other: ["Other error", "Decisions with an attempt that failed for another reason (likely a bug of the arena)"],
    } as Record<string, [string, string]>,
    fallbackTitle: "Decisions with no valid answer after every attempt: the game played a fallback move",
    tokens: "Tokens / decision",
    tokensTitle: "Tokens read (cache included) and written per decision, retries included",
    latency: "Latency",
    latencyTitle: "Average real time of a decision, retries included",
    byRole: "By role",
    behavior: "Playing style",
    behaviorExplain:
      "Computed by code from the transcripts, no AI involved. Each cell: share of the occasions where the behaviour happened, and in brackets the number of occasions. Hover a heading for its definition. A fact, not a verdict: voting against another wolf can be a ploy.",
    occasions: (n) => `${n} occasion(s)`,
    seeCases: "See the decisions behind it",
  },
  bettors: {
    title: "Bettors",
    explain:
      "Every game aired on Twitch, reruns included, opens a prediction on who will win, or short ones pop up while it plays: who is voted out, who the werewolves devour… Bets are made with channel points, earned by watching the stream: nothing to pay.",
    partial:
      "Twitch only names the ten biggest bettors of each answer: small bets do not show here. Net gain = points paid out − points bet.",
    sort: "Sort by",
    sorts: [["net", "Net gain"], ["won", "Points paid out"], ["used", "Points bet"], ["bets", "Bets"], ["wins", "Bets won"]],
    rank: "#",
    bettor: "Bettor",
    net: "Net gain",
    won: "Paid out",
    used: "Bet",
    bets: "Bets",
    wins: "Won",
    summary: (predictions, points) => `${predictions} settled prediction(s) · ${points} points bet by these bettors.`,
    none: "No bet settled yet. Head to the Twitch stream to bet your channel points!",
  },
  cases: {
    back: "← Leaderboard",
    show: "Show",
    occurred: "The behaviour happened",
    notOccurred: "It did not happen",
    both: "Every occasion",
    total: (shown, total) => `${total} decision(s)${shown < total ? `, the ${shown} most recent shown` : ""}.`,
    withoutReferences: (n) => `${n} seat(s) computed before decisions were kept: counted in the leaderboard, missing from this list.`,
    none: "No decision.",
    match: "Game",
    round: "Round",
    player: "Player",
    decision: "Decision",
    thought: "Thought",
    verdict: "Verdict",
    yes: "yes",
    no: "no",
    fallback: "fallback",
    open: "Open in the replay",
    errors: "Refused answers",
  },
};

const dictionaries = { fr, en } satisfies Record<string, Messages>;
export type Lang = keyof typeof dictionaries;
export const languages = Object.keys(dictionaries) as Lang[];

export function isLang(value: string | null | undefined): value is Lang {
  return !!value && value in dictionaries;
}

const StorageKey = "arena.lang";
const stored = (() => {
  try {
    return localStorage.getItem(StorageKey);
  } catch {
    return null;
  }
})();

// Until the visitor chooses, the site follows the channel's language (setDefaultLang).
let chosen: Lang | undefined = isLang(stored) ? stored : undefined;
let fallback: Lang = navigator.language.toLowerCase().startsWith("fr") ? "fr" : "en";
let forced: Lang | undefined;
const listeners = new Set<() => void>();

/** The language the page is shown in. */
export function currentLang(): Lang {
  return current();
}

function current(): Lang {
  return forced ?? chosen ?? fallback;
}

function notify() {
  document.documentElement.lang = current();
  for (const listener of listeners) listener();
}

/** Texts in the current language. Components call useLang() first, so they follow changes. */
export function t(): Messages {
  return dictionaries[current()];
}

/** The visitor's choice, kept on this browser. */
export function chooseLang(lang: Lang) {
  chosen = lang;
  try {
    localStorage.setItem(StorageKey, lang);
  } catch {
    // Private mode: the choice lasts until the tab closes.
  }
  notify();
}

/** The channel's language, used until the visitor chooses one. */
export function setDefaultLang(lang: string | undefined) {
  if (!isLang(lang) || lang === fallback) return;
  fallback = lang;
  notify();
}

/**
 * A language imposed on the whole page (the stream follows the match on air). Applied at
 * once, before the page renders its texts.
 */
export function forceLang(lang: string | undefined) {
  const next = isLang(lang) ? lang : undefined;
  if (next === forced) return;
  forced = next;
  queueMicrotask(notify);
}

export function useLang(): Lang {
  return useSyncExternalStore(
    (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    current,
  );
}
