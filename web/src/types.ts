// Shapes of the server's JSON (camelCase, enums as strings, nulls omitted).

export type Visibility = "Public" | "Restricted" | "Omniscient";

export interface GameEvent {
  sequence: number;
  round: number;
  phase: string;
  type: string;
  visibility: Visibility;
  audience: number[];
  actor?: number;
  target?: number;
  text?: string;
  data?: Record<string, string>;
  timeMs: number;
}

export interface TimelineDecision {
  index: number;
  actor: number;
  kind: string;
  target?: number;
  text?: string;
  amount?: number;
  thought?: string;
  isFallback: boolean;
  attempts: number;
  errors: string[];
  costUsd: number;
}

export interface TimelineItem {
  index: number;
  timeMs: number;
  event?: GameEvent;
  decision?: TimelineDecision;
}

export interface TimelineSeat {
  seat: number;
  name: string;
  model: string;
  personality: string;
  memory: string;
  language: string;
  role?: string;
  team?: string;
  won?: boolean;
}

export interface MatchTimeline {
  matchId: string;
  number: number;
  gameType: string;
  ranked: boolean;
  outcome?: string;
  reason?: string;
  seats: TimelineSeat[];
  items: TimelineItem[];
  durationMs: number;
  costUsd: number;
  playedAt?: string;
}

export type ChannelStatus = "Idle" | "Live" | "Intermission";

export interface ChannelSnapshot {
  status: ChannelStatus;
  match?: MatchTimeline;
  isReplay: boolean;
  items: TimelineItem[];
  /** This intermission also shows the bettors' leaderboard. */
  bettors?: boolean;
}

/** A spectator who bet channel points: net = points paid out minus points bet. */
export interface BettorStats {
  login: string;
  name: string;
  bets: number;
  wins: number;
  pointsUsed: number;
  pointsWon: number;
  net: number;
}

/** The live slot on now, or the next one: new matches at an announced time. */
export interface LiveSlotInfo {
  start: string;
  end: string;
  matches: number;
  title: string;
  /** Where its time is read (Europe/Paris...). */
  timeZone: string;
  onNow: boolean;
}

/** The channel's followers: how many, the goal, the newest. */
export interface FollowersInfo {
  total?: number | null;
  goal: number;
  recent: { name: string; at: string }[];
}

/** A clip of the stream at a highlight of a match. */
export interface ClipInfo {
  id: string;
  url: string;
  matchId: string;
  matchNumber: number;
  title: string;
  createdAt: string;
}

/** A spectator's winning bet. */
export interface RecentWin {
  name: string;
  matchNumber: number;
  pointsUsed: number;
  pointsWon: number;
  settledAt: string;
}

export interface BettorsResponse {
  bettors: BettorStats[];
  /** Settled predictions with known bettors in the period. */
  predictions: number;
  pointsUsed: number;
}

export interface MatchSummary {
  id: string;
  number: number;
  gameType: string;
  status: string;
  ranked: boolean;
  players: number;
  models: string[];
  outcome?: string;
  endedAt?: string;
  costUsd: number;
  broadcastCount: number;
}

export interface BudgetStatus {
  monthSpent: number;
  monthLimit: number;
  daySpent: number;
  dayLimit?: number;
  maxPerMatch: number;
  remaining: number;
}

/** Volumes of the stream page, 0 (off) to 100. */
export interface StreamSound {
  music: number;
  effects: number;
}

export interface ChannelInfo {
  now: ChannelSnapshot;
  upcoming: MatchSummary[];
  recent: MatchSummary[];
  budget: BudgetStatus;
  /** The channel's language: the site's until the visitor picks one. */
  language: string;
  sound: StreamSound;
}

export interface ModelStats {
  model: string;
  games: number;
  wins: number;
  costUsd: number;
  fallbacks: number;
  winRate: number;
}

export interface ModelRoleStats {
  model: string;
  role: string;
  games: number;
  wins: number;
  winRate: number;
}

/** One behaviour indicator, pooled: rate = value / opportunities (a share, or an average for tokens and ms). */
export interface BehaviorStats {
  model: string;
  /** Null: every role. */
  role?: string | null;
  key: string;
  value: number;
  opportunities: number;
  games: number;
  rate: number;
}

/** A decision a behaviour indicator rests on (/api/behavior/{key}). */
export interface BehaviorCase {
  matchId: string;
  number: number;
  ranked: boolean;
  playedAt?: string;
  seat: number;
  seatName: string;
  model: string;
  role?: string | null;
  /** Index of the decision: the replay opens at it. */
  action: number;
  round?: number | null;
  occurred: boolean;
  kind: string;
  target?: number | null;
  targetName?: string | null;
  text?: string | null;
  thought?: string | null;
  isFallback: boolean;
  errors: string[];
}

export interface BehaviorCases {
  total: number;
  cases: BehaviorCase[];
  /** Seats computed before decisions were kept: counted in the leaderboard, not listed. */
  seatsWithoutReferences: number;
}

export interface StatsResponse {
  models: ModelStats[];
  behavior: BehaviorStats[];
  roles: ModelRoleStats[];
}
