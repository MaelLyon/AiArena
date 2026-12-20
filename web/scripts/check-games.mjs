// Keeps the games apart: a game (src/games/<type>/) may import the arena's shared code but no
// other game, and the arena reaches a game only through src/games/index.ts and types.ts.
// Run by `npm run build`; exits with an error listing each forbidden import.
import { readdirSync, readFileSync, statSync } from "node:fs";
import { dirname, join, relative, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const src = resolve(dirname(fileURLToPath(import.meta.url)), "../src");
const games = join(src, "games");

function files(dir) {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? files(path) : /\.(ts|tsx)$/.test(name) ? [path] : [];
  });
}

/** The game a path belongs to, or undefined for the arena's code and games/index|types. */
function gameOf(path) {
  const rel = relative(games, path);
  if (rel === "" || rel.startsWith("..")) return undefined;
  const parts = rel.split(sep);
  // games/index and games/types are the arena's door; anything else names a game's folder.
  return parts.length > 1 || !/^(index|types)(\.tsx?)?$/.test(parts[0]) ? parts[0] : undefined;
}

const errors = [];
for (const file of files(src)) {
  const owner = gameOf(file);
  const source = readFileSync(file, "utf8");
  for (const [, spec] of source.matchAll(/(?:import|export)[^"']*?from\s*["']([^"']+)["']|import\s*["']([^"']+)["']/g)) {
    if (!spec || !spec.startsWith(".")) continue;
    const target = gameOf(resolve(dirname(file), spec));
    if (target === undefined || target === owner) continue;
    // The registry is the one place that names the games.
    if (owner === undefined && relative(src, file) === join("games", "index.ts")) continue;
    errors.push(`${relative(src, file)} imports ${spec}: ${owner ? `the game "${owner}" may not use the game "${target}"` : `use games/index.ts, not the game "${target}" directly`}`);
  }
}

if (errors.length > 0) {
  console.error("Games must stay apart:\n  " + errors.join("\n  "));
  process.exit(1);
}
console.log(`Games kept apart (${readdirSync(games).filter((n) => statSync(join(games, n)).isDirectory()).length} game(s)).`);
