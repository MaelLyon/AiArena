import type { GameModule } from "./types";
import type { Lang } from "../i18n";
import { werewolf } from "./werewolf";

// The only file that lists the games. Adding a game: create games/<type>/ exporting a
// GameModule, add it here. scripts/check-games.mjs keeps the games apart.

const modules: GameModule[] = [werewolf as unknown as GameModule];

export type { GameModule } from "./types";

/** The module of a game type; undefined for a game this site does not know. */
export function gameModule(type: string | undefined): GameModule | undefined {
  return type ? modules.find((m) => m.type === type.toLowerCase()) : undefined;
}

/** A role label when the game is not known (statistics across games). */
export function anyRoleLabel(role: string, lang?: Lang) {
  for (const m of modules) {
    const label = m.roleLabel(role, lang);
    if (label !== role) return label;
  }
  return role;
}

/** Column and explanation of a game's behaviour indicator (statistics across games); undefined when no game knows it. */
export function anyBehaviorLabel(key: string): [string, string] | undefined {
  for (const m of modules) {
    const label = m.behaviorLabel?.(key);
    if (label) return label;
  }
  return undefined;
}

/** An outcome label when only the outcome is known. */
export function outcomeLabel(gameType: string | undefined, outcome?: string) {
  return gameModule(gameType)?.outcomeLabel(outcome) ?? outcome;
}
