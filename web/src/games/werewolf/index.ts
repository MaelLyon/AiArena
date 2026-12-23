import { pixelIcon } from "../../arena";
import type { GameModule } from "../types";
import { tw } from "./i18n";
import { ChatLog, PlayerList, SeatCard } from "./Extension";
import { Setup } from "./Setup";
import { Stage } from "./Stage";
import { MatchStats } from "./Stats";
import { StreamScene, StreamStatus } from "./StreamScene";
import { fold, initialView, outcomeLabel, reasonLabel, roleLabel, rolePortrait, type GameView } from "./view";
import "./werewolf.css";

export const werewolf: GameModule<GameView> = {
  type: "werewolf",
  name: () => tw().game,
  initialView,
  fold,
  outcomeLabel,
  reasonLabel,
  roleLabel,
  behaviorLabel: (key) => tw().behavior[key],
  outcomeIcon: (outcome) => (outcome === "Village" ? pixelIcon("win-village") : outcome === "Werewolves" ? pixelIcon("win-wolves") : undefined),
  roleArt: rolePortrait,
  chapters: (items) =>
    items
      .filter((i) => i.event?.type === "night_started" || i.event?.type === "day_started")
      .map((i) => ({
        label: i.event!.type === "night_started" ? tw().chapters.night(i.event!.round) : tw().chapters.day(i.event!.round),
        timeMs: i.timeMs,
      })),
  Stage,
  StreamScene,
  streamMusic: (view) => (view.phase === "night" ? "night" : view.phase === "day" ? "day" : undefined),
  outcomeEffect: (outcome) => (outcome === "Village" ? "village" : outcome === "Werewolves" ? "wolves" : undefined),
  StreamStatus,
  SeatCard,
  PlayerList,
  ChatLog,
  Stats: MatchStats,
  Setup,
};
