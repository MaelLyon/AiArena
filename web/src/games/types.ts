import type { ComponentType } from "react";
import type { MatchTimeline, TimelineItem, TimelineSeat } from "../types";
import type { Lang } from "../i18n";
import type { Effect, Music } from "../sound";

// The contract between the arena's pages and a game. A game lives in games/<type>/, imports
// only the arena's shared code (never another game), and registers itself in games/index.ts.
// The pages know nothing of its rules: they fold the timeline with it and render its parts.

/** What the arena reads in every game view: the clock, so it can tick between events. */
export interface BaseView {
  timeMs: number;
}

export interface Chapter {
  label: string;
  timeMs: number;
}

export interface GameModule<V extends BaseView = BaseView> {
  /** The server's game type, e.g. "werewolf". */
  type: string;
  /** Name of the game in the current language. */
  name(): string;

  /** The view before the first event. */
  initialView(seats: TimelineSeat[]): V;
  /** Applies timeline items in order. Hidden mode adds what only the players know. */
  fold(view: V, items: TimelineItem[], showHidden: boolean): V;

  outcomeLabel(outcome?: string): string | undefined;
  /** The server explains the end in English; spectators read it in their language. */
  reasonLabel(reason?: string): string | undefined;
  /** Role or seat label by the engine's name; the name itself when unknown. */
  /** In the site's language, or in `lang` when given. */
  roleLabel(role: string, lang?: Lang): string;
  /** Leaderboard: column and explanation of one of the game's behaviour indicators, by the server's key. */
  behaviorLabel?(key: string): [string, string] | undefined;
  /** Icon of an outcome on the stream's end screen. */
  outcomeIcon?(outcome?: string): string | undefined;
  /** Portrait of a role on the stream's end cards. */
  roleArt?(role: string): string | undefined;
  /** Jump points of a replay. */
  chapters(items: TimelineItem[]): Chapter[];

  /** Site: the table and the feed. */
  Stage: ComponentType<{ view: V; showHidden: boolean }>;
  /**
   * Stream: the scene between the top bar and the ticker, 1920x1080 or, when `vertical`,
   * 1080x1920 (phones). Vertical leaves about 1080x1660 to the scene.
   */
  /** The stream's music at this point of the match; none: the interlude. */
  streamMusic?(view: V): Music | undefined;
  /** The effect the stream plays when a match ends. */
  outcomeEffect?(outcome: string | undefined): Effect | undefined;
  StreamScene: ComponentType<{ view: V; showHidden: boolean; matchId?: string; vertical?: boolean }>;
  /** Stream: phase and clock in the top bar. */
  StreamStatus: ComponentType<{ view: V }>;
  /**
   * Twitch extension: what a viewer reads when hovering a seat of the stream scene (the
   * scene marks each seat's element with data-seat). Absent: no hover card.
   */
  SeatCard?: ComponentType<{ view: V; seat: number; showHidden: boolean }>;
  /**
   * Twitch extension panels (panel, video component, mobile): the players, each opening its
   * SeatCard when picked. Fits any width from a phone to a 318 px panel.
   */
  PlayerList?: ComponentType<{ view: V; showHidden: boolean }>;
  /** Twitch extension: the whole conversation so far, to scroll through. */
  ChatLog?: ComponentType<{ view: V }>;
  /** Replay: statistics under the result. */
  Stats?: ComponentType<{ timeline: MatchTimeline }>;
  /**
   * Admin (French only): the options of one match. Starts from the configured options and
   * reports the chosen ones, as the server expects them.
   */
  Setup?: ComponentType<{ options: Record<string, string | null>; players: number | ""; onChange: (options: Record<string, string>) => void }>;
}
