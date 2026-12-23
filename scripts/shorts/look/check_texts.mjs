// The AIs' lines in English are those of the match, word for word: node check_texts.mjs <shorts-data> texts/23.json
import { readFileSync } from "node:fs";
import { checkQuote, readMatch } from "../story.mjs";
// "139b" is another part of item 139.
const text = JSON.parse(readFileSync(process.argv[3], "utf8")), match = readMatch(process.argv[2], text.match);
for (const [item, thought] of Object.entries(text.quotes)) {
  const i = match.items.find((x) => x.index === parseInt(item)), source = thought ? i.decision.thought : i.event.text;
  // "aliases": how a player is called when two are played by the same AI; the match must have that very player there.
  const quote = text.en.lines[item].map((l) => (typeof l === "string" ? l : l[0])).join(" ").replace(/[“”]/g, "").replace(/\[([^\]]+)\]/g, (all, who) => text.aliases?.[who] ?? all);
  checkQuote(quote, source, match.seats, item);
  console.log(`${item}: ok`);
}
