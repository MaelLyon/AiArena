import { pixelArt, seatLabels } from "../../arena";
import { t, type Lang } from "../../i18n";
import type { TimelineItem, TimelineSeat } from "../../types";
import { tw } from "./i18n";

// Werewolf: folds timeline items into what the table shows. The same code serves the live channel
// (items arrive over time) and replays (items up to the cursor).

export interface SeatView {
  seat: number;
  /** Shown name: the model playing the seat. */
  name: string;
  /** Name the player goes by in the game; the players' messages use it. */
  player: string;
  model: string;
  personality: string;
  memory: string;
  alive: boolean;
  /** Role known to the spectator: secret in hidden mode, or revealed at death / at the end. */
  role?: string;
  roleRevealed: boolean;
  ready: boolean;
  typing: boolean;
  votesAgainst: number;
  votedFor?: number;
  /** Elected mayor: their vote counts double. */
  mayor: boolean;
  /** Linked by Cupid (known to the spectator in hidden mode, or once revealed by a death). */
  lover: boolean;
  /** Marked by the Crow: starts today's vote with two votes against them (kept apart from the cast votes). */
  crowMarked: boolean;
  lastMessage?: { text: string; timeMs: number; wolf: boolean };
  /** Latest private reasoning (hidden mode only). */
  lastThought?: { text: string; timeMs: number };
  won?: boolean;
}

export type FeedKind = "speech" | "wolf" | "system" | "phase" | "vote" | "secret" | "thought" | "interrupted" | "death" | "result";

export interface FeedEntry {
  key: string;
  timeMs: number;
  kind: FeedKind;
  actor?: number;
  target?: number;
  text: string;
  note?: string;
  /** Role revealed by a death. */
  role?: string;
  /** A role just used its power: the stream announces it with that role's portrait. */
  power?: string;
  /** Happened at night (night results are told at dawn, after the day has begun). */
  night?: boolean;
}

// Phase entries carry what they open in `note`: "start", "night" or "day".

export interface GameView {
  phase: "setup" | "night" | "day" | "end";
  round: number;
  timeMs: number;
  seats: SeatView[];
  feed: FeedEntry[];
  discussion?: { startMs: number; durationMs: number; wolves: boolean; campaign?: boolean };
  /** Day 1 mayor election under way (candidacies, campaign, vote). */
  election?: boolean;
  outcome?: string;
  reason?: string;
  /** Werewolves dealt at the start (public). */
  werewolves?: number;
  /** The village's last verdict: who went, with how many votes. */
  lastEliminated?: { seat: number; votes?: number };
}

export const roleLabel = (role: string, lang?: Lang) => tw(lang).roles[role] ?? role;

export const outcomeLabel = (outcome?: string) => (outcome ? tw().outcomes[outcome] ?? outcome : undefined);

/** The engine explains the end in English; spectators read it in their language. */
export function reasonLabel(reason?: string) {
  if (!reason) return undefined;
  const r = tw().reasons;
  if (reason.startsWith("All werewolves")) return r.allWolvesDead;
  if (reason.startsWith("Werewolves equal")) return r.wolvesEqual;
  if (reason.startsWith("The lovers")) return r.lovers;
  if (reason.startsWith("Match budget")) return t().stopped;
  const draw = /No winner after (\d+) days/.exec(reason);
  return draw ? r.noWinner(draw[1]) : reason;
}

export function initialView(seats: TimelineSeat[]): GameView {
  const labels = seatLabels(seats);
  return {
    phase: "setup",
    round: 0,
    timeMs: 0,
    feed: [],
    seats: seats.map((s, i) => ({
      seat: s.seat,
      name: labels[i],
      player: s.name,
      model: s.model,
      personality: s.personality,
      memory: s.memory,
      alive: true,
      roleRevealed: false,
      ready: false,
      typing: false,
      votesAgainst: 0,
      mayor: false,
      lover: false,
      crowMarked: false,
    })),
  };
}

/**
 * Decisions whose reasoning gets a bubble at the table: night actions and votes. Thoughts
 * behind each message stay in the feed, so the table is not covered with them.
 */
const KeyThoughtKinds = new Set(["kill", "inspect", "protect", "vote", "elect", "appoint", "run", "decide", "link", "spy", "heal", "poison", "shoot"]);

/** Applies items in order. Hidden mode adds secret events, typing and the players' thoughts. */
export function fold(view: GameView, items: TimelineItem[], showHidden: boolean): GameView {
  const next: GameView = { ...view, seats: view.seats.map((s) => ({ ...s })), feed: [...view.feed] };
  for (const item of items) apply(next, item, showHidden);
  return next;
}

function apply(v: GameView, item: TimelineItem, showHidden: boolean) {
  v.timeMs = Math.max(v.timeMs, item.timeMs);
  const name = (seat?: number) => (seat === undefined ? "?" : v.seats[seat]?.player ?? `#${seat}`);
  const f = tw().feed;
  const push = (kind: FeedKind, text: string, extra: Partial<FeedEntry> = {}) =>
    v.feed.push({ key: `${item.index}`, timeMs: item.timeMs, kind, text, ...(extra.power ? { night: item.event?.phase === "night" } : {}), ...extra });

  const d = item.decision;
  if (d) {
    const seat = v.seats[d.actor];
    // A message being typed is visible in any chat app: shown in both modes.
    if (d.kind === "speak" && seat) seat.typing = true;
    if (showHidden && d.thought && seat && KeyThoughtKinds.has(d.kind)) seat.lastThought = { text: d.thought, timeMs: item.timeMs };
    if (showHidden && d.thought) {
      push("thought", d.thought, {
        actor: d.actor,
        note: d.isFallback ? f.fallback(d.attempts) : undefined,
      });
    } else if (showHidden && d.isFallback) {
      push("thought", f.noValidAnswer, { actor: d.actor, note: d.errors.at(-1) });
    }
    return;
  }

  const e = item.event;
  if (!e) return;
  if (e.visibility !== "Public" && !showHidden) return;
  const actor = e.actor !== undefined ? v.seats[e.actor] : undefined;
  const target = e.target !== undefined ? v.seats[e.target] : undefined;

  switch (e.type) {
    case "game_started":
      v.werewolves = Number(e.data?.werewolves ?? 0) || undefined;
      push("phase", f.gameStarted(e.data?.players, e.data?.werewolves), { note: "start" });
      break;
    case "role_assigned":
      if (actor) actor.role = e.data?.role;
      break;
    case "wolves_revealed":
      break;
    case "night_started":
      v.phase = "night";
      v.round = e.round;
      v.discussion = undefined;
      resetRound(v, true);
      push("phase", f.night(e.round), { note: "night" });
      break;
    case "day_started":
      v.phase = "day";
      v.round = e.round;
      v.discussion = undefined;
      resetRound(v);
      push("phase", f.day(e.round), { note: "day" });
      break;
    case "discussion_started": {
      const wolves = e.visibility !== "Public";
      const campaign = !wolves && !!v.election;
      v.discussion = { startMs: e.timeMs, durationMs: Number(e.data?.durationSeconds ?? 0) * 1000, wolves, campaign };
      for (const s of v.seats) s.ready = false;
      push("system", wolves ? f.wolvesConfer : campaign ? f.campaign : f.debateOpen);
      break;
    }
    case "speech":
    case "wolf_message":
      if (actor) {
        actor.typing = false;
        actor.ready = false;
        actor.lastMessage = { text: e.text ?? "", timeMs: e.timeMs, wolf: e.type === "wolf_message" };
      }
      push(e.type === "speech" ? "speech" : "wolf", e.text ?? "", { actor: e.actor });
      break;
    case "player_ready":
      if (actor) actor.ready = true;
      break;
    case "player_unready":
      if (actor) actor.ready = false;
      break;
    case "message_interrupted":
      if (actor) actor.typing = false;
      push("interrupted", e.text ?? "", { actor: e.actor });
      break;
    case "discussion_ended":
      v.discussion = undefined;
      for (const s of v.seats) s.typing = false;
      push("system", f.discussionEnded(tw().discussionEnds[e.data?.reason ?? ""] ?? e.data?.reason ?? ""));
      break;
    case "wolf_vote":
      push("secret", f.wolfVote(name(e.actor), name(e.target)), { actor: e.actor, target: e.target });
      break;
    case "wolves_chose_victim":
      push("secret", f.wolvesAttack(name(e.target)), { target: e.target, power: "Werewolf" });
      break;
    case "seer_result":
      push("secret", f.seerResult(name(e.target), tw().teams[e.data?.team ?? ""] ?? e.data?.team ?? "?"), {
        actor: e.actor,
        target: e.target,
        power: "Seer",
      });
      break;
    case "doctor_protected":
      push("secret", f.doctorProtects(name(e.target)), { actor: e.actor, target: e.target, power: "Doctor" });
      break;
    case "no_death":
      push("system", f.noDeath);
      break;
    case "player_killed":
      if (target) kill(target, e.data?.role);
      push("death", f.devoured(name(e.target), roleText(e.data?.role)), { target: e.target, role: e.data?.role, note: "night" });
      break;
    case "vote_cast":
      if (actor) actor.votedFor = e.target;
      if (target) target.votesAgainst += actor?.mayor ? 2 : 1;
      push("vote", f.voteAgainst(name(e.actor), name(e.target)), { actor: e.actor, target: e.target });
      break;
    case "player_eliminated":
      if (target) kill(target, e.data?.role);
      if (e.target !== undefined) v.lastEliminated = { seat: e.target, votes: e.data?.votes ? Number(e.data.votes) : undefined };
      push("death", f.eliminated(name(e.target), roleText(e.data?.role)), { target: e.target, role: e.data?.role, note: "vote" });
      break;
    case "vote_tied":
      push("system", f.tie);
      break;
    case "mayor_candidate":
      v.election = true;
      if (actor) actor.lastMessage = { text: e.text ?? "", timeMs: e.timeMs, wolf: false };
      push("speech", f.candidacy(e.text ?? ""), { actor: e.actor });
      break;
    case "mayor_tie_broken":
      push("system", f.mayorTieBreak(name(e.actor), name(e.target)), { actor: e.actor, target: e.target });
      break;
    case "mayor_vote_cast":
      push("vote", f.mayorVote(name(e.actor), name(e.target)), { actor: e.actor, target: e.target });
      break;
    case "mayor_elected":
      v.election = false;
      for (const s of v.seats) s.mayor = s.seat === e.target;
      push("system", f.mayorElected(name(e.target)), { target: e.target });
      break;
    case "lovers_linked": {
      const lovers = (e.data?.lovers ?? "").split(",").map(Number);
      for (const s of lovers) if (v.seats[s]) v.seats[s].lover = true;
      push("secret", f.lovers(name(lovers[0]), name(lovers[1])), { actor: e.actor, power: "Cupid" });
      break;
    }
    case "lover_died":
      if (target) kill(target, e.data?.role);
      if (target) target.lover = true;
      if (actor) actor.lover = true;
      push("death", f.heartbreak(name(e.target), name(e.actor), roleText(e.data?.role)), {
        target: e.target,
        role: e.data?.role,
        note: "night",
      });
      break;
    case "little_girl_spied":
      push("secret", f.littleGirlSpies(name(e.actor)), { actor: e.actor, power: "LittleGirl" });
      break;
    case "little_girl_spotted":
      push("secret", f.littleGirlSpotted(name(e.target)), { target: e.target, power: "Werewolf" });
      break;
    case "witch_saw_victim":
      break;
    case "elder_resisted":
      push("secret", f.elderResisted(name(e.target)), { target: e.target, power: "Elder" });
      break;
    case "powers_lost":
      push("death", f.powersLost(name(e.actor)), { actor: e.actor });
      break;
    case "idiot_revealed":
      if (target) {
        target.role = e.data?.role ?? "Idiot";
        target.roleRevealed = true;
      }
      push("system", f.idiotRevealed(name(e.target)), { target: e.target, power: "Idiot" });
      break;
    case "crow_marked":
      if (target) target.crowMarked = true;
      push("system", f.crowMarked(name(e.target)), { target: e.target, power: "Crow" });
      break;
    case "fox_result": {
      const group = (e.data?.players ?? "").split(",").filter(Boolean).map((s) => name(Number(s)));
      push("secret", f.foxResult(name(e.actor), group.join(", "), e.data?.found === "True"), { actor: e.actor, target: e.target, power: "Fox" });
      break;
    }
    case "witch_healed":
      push("secret", f.witchHeals(name(e.target)), { actor: e.actor, target: e.target, power: "Witch" });
      break;
    case "witch_poisoned":
      push("secret", f.witchPoisons(name(e.target)), { actor: e.actor, target: e.target, power: "Witch" });
      break;
    case "hunter_shot":
      if (target) kill(target, e.data?.role);
      push("death", f.hunterShot(name(e.actor), name(e.target), roleText(e.data?.role)), {
        target: e.target,
        role: e.data?.role,
        note: "vote",
      });
      break;
    case "mayor_appointed":
      for (const s of v.seats) s.mayor = s.seat === e.target;
      push("system", f.mayorAppointed(name(e.actor), name(e.target)), { actor: e.actor, target: e.target });
      break;
    case "game_ended": {
      v.phase = "end";
      v.discussion = undefined;
      v.outcome = e.data?.outcome;
      v.reason = reasonLabel(e.text);
      const winners = new Set((e.data?.winners ?? "").split(",").filter(Boolean).map(Number));
      for (const pair of (e.data?.roles ?? "").split(",")) {
        const [seat, role] = pair.split(":");
        const s = v.seats[Number(seat)];
        if (s && role) {
          s.role = role;
          s.roleRevealed = true;
        }
      }
      for (const s of v.seats) s.won = winners.has(s.seat);
      push("result", outcomeLabel(e.data?.outcome) ?? f.gameOver);
      break;
    }
    default:
      push("system", e.text ?? e.type);
  }
}

function resetRound(v: GameView, night = false) {
  for (const s of v.seats) {
    // The Crow's mark is announced at dawn and holds for that day's vote.
    if (night) s.crowMarked = false;
    s.ready = false;
    s.typing = false;
    s.votesAgainst = 0;
    s.votedFor = undefined;
  }
}

function kill(seat: SeatView, role?: string) {
  seat.alive = false;
  seat.typing = false;
  if (role) {
    seat.role = role;
    seat.roleRevealed = true;
  }
}

function roleText(role?: string) {
  return role ? tw().reveal(role, roleLabel(role)) : "";
}

const rolePortraits: Record<string, string> = {
  Werewolf: "role-werewolf",
  Villager: "role-villager",
  Seer: "role-seer",
  Doctor: "role-doctor",
  Witch: "role-witch",
  Hunter: "role-hunter",
  Cupid: "role-cupid",
  LittleGirl: "role-littlegirl",
  Elder: "role-elder",
  Idiot: "role-idiot",
  Crow: "role-crow",
  Fox: "role-fox",
};
/** Portrait of a role; undefined for a role without art. */
export function rolePortrait(role: string) {
  const file = rolePortraits[role];
  return file ? pixelArt(file) : undefined;
}
