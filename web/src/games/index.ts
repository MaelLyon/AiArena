import type { GameModule } from "./types";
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
export function anyRoleLabel(role: string) {
  for (const m of modules) {
    const label = m.roleLabel(role);
    if (label !== role) return label;
  }
  return role;
}

/** An outcome label when only the outcome is known. */
export function outcomeLabel(gameType: string | undefined, outcome?: string) {
  return gameModule(gameType)?.outcomeLabel(outcome) ?? outcome;
}
