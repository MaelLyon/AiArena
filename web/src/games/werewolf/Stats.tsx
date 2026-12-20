import { seatLabels } from "../../arena";
import { t, useLang } from "../../i18n";
import type { MatchTimeline } from "../../types";
import { tw } from "./i18n";
import { roleLabel } from "./view";

interface PlayerStats {
  seat: number;
  name: string;
  player: string;
  role?: string;
  won?: boolean;
  calls: number;
  costUsd: number;
  fallbacks: number;
  messages: number;
  chars: number;
  thoughts: number;
  /** Messages close to one this player had already written. */
  repeats: number;
  votes: number;
  /** Day votes against a werewolf. */
  wolfVotes: number;
  votesReceived: number;
  /** Round of death; undefined when alive at the end. */
  diedRound?: number;
}

/** Words of a message, for a rough "same thing again" test. */
function words(text: string) {
  return new Set(text.toLowerCase().normalize("NFD").replace(/[^a-z0-9 ]/g, " ").split(/\s+/).filter((w) => w.length > 3));
}

function similar(a: Set<string>, b: Set<string>) {
  if (a.size === 0 || b.size === 0) return false;
  let shared = 0;
  for (const w of a) if (b.has(w)) shared++;
  return shared / Math.min(a.size, b.size) >= 0.6;
}

export function computeStats(timeline: MatchTimeline) {
  const labels = seatLabels(timeline.seats);
  const roles = new Map(timeline.seats.map((s) => [s.seat, s.role ?? undefined]));
  const players: PlayerStats[] = timeline.seats.map((s, i) => ({
    seat: s.seat,
    name: labels[i],
    player: s.name,
    role: s.role ?? undefined,
    won: s.won ?? undefined,
    calls: 0,
    costUsd: 0,
    fallbacks: 0,
    messages: 0,
    chars: 0,
    thoughts: 0,
    repeats: 0,
    votes: 0,
    wolfVotes: 0,
    votesReceived: 0,
  }));
  const said = new Map<number, Set<string>[]>();
  let messages = 0;
  let days = 0;

  for (const item of timeline.items) {
    const d = item.decision;
    if (d) {
      const p = players[d.actor];
      if (!p) continue;
      p.calls++;
      p.costUsd += d.costUsd;
      if (d.isFallback) p.fallbacks++;
      if (d.thought) p.thoughts++;
      continue;
    }
    const e = item.event;
    if (!e) continue;
    const actor = e.actor !== undefined ? players[e.actor] : undefined;
    const target = e.target !== undefined ? players[e.target] : undefined;
    switch (e.type) {
      case "speech":
      case "wolf_message": {
        if (!actor || !e.text) break;
        messages++;
        actor.messages++;
        actor.chars += e.text.length;
        const mine = said.get(actor.seat) ?? [];
        const current = words(e.text);
        if (mine.some((w) => similar(w, current))) actor.repeats++;
        mine.push(current);
        said.set(actor.seat, mine);
        break;
      }
      case "vote_cast":
        if (actor) {
          actor.votes++;
          if (e.target !== undefined && roles.get(e.target) === "Werewolf") actor.wolfVotes++;
        }
        if (target) target.votesReceived++;
        break;
      case "player_killed":
      case "player_eliminated":
        if (target) target.diedRound = e.round;
        break;
      case "day_started":
        days = Math.max(days, e.round);
        break;
    }
  }

  const totals = {
    calls: players.reduce((s, p) => s + p.calls, 0),
    fallbacks: players.reduce((s, p) => s + p.fallbacks, 0),
    messages,
    days,
    repeats: players.reduce((s, p) => s + p.repeats, 0),
  };
  return { players, totals };
}

const usd = (v: number) => `${v.toFixed(4)} $`;

/** Per-player figures of a finished match: what each AI cost, said and voted. */
export function MatchStats({ timeline }: { timeline: MatchTimeline }) {
  useLang();
  const s = tw().stats;
  const { players, totals } = computeStats(timeline);
  const minutes = Math.round(timeline.durationMs / 60000);
  return (
    <div className="match-stats">
      <h3>{s.title}</h3>
      <p className="muted">
        {s.summary(minutes, totals.days, totals.calls, totals.messages, timeline.costUsd.toFixed(4))}
        {totals.fallbacks > 0 && s.invalidTotal(totals.fallbacks)}
      </p>
      <table className="stats">
        <thead>
          <tr>
            <th>{t().lineup.player}</th>
            <th>{t().lineup.role}</th>
            <th title={s.callsTitle}>{s.calls}</th>
            <th>{s.cost}</th>
            <th title={s.messagesTitle}>{s.messages}</th>
            <th title={s.repeatsTitle}>{s.repeats}</th>
            <th title={s.rightVotesTitle}>{s.rightVotes}</th>
            <th title={s.votesReceivedTitle}>{s.votesReceived}</th>
            <th>{s.fate}</th>
          </tr>
        </thead>
        <tbody>
          {players.map((p) => (
            <tr key={p.seat} className={p.won ? "won" : ""}>
              <td>
                {p.player}
                <small className="muted"> · {p.name}</small>
              </td>
              <td>{p.role ? roleLabel(p.role) : "?"}</td>
              <td>
                {p.calls}
                {p.fallbacks > 0 && <small className="muted">{s.invalid(p.fallbacks)}</small>}
              </td>
              <td>{usd(p.costUsd)}</td>
              <td>
                {p.messages}
                {p.messages > 0 && <small className="muted">{s.chars(Math.round(p.chars / p.messages))}</small>}
              </td>
              <td>{p.repeats}</td>
              <td>{p.role === "Werewolf" ? "—" : `${p.wolfVotes}/${p.votes}`}</td>
              <td>{p.votesReceived}</td>
              <td>{p.diedRound === undefined ? s.alive : s.diedAt(p.diedRound)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
