// The AIs' lines in English are those of the match, word for word: node check_texts.mjs <shorts-data> texts/23.json
import { readFileSync } from "node:fs";
import { checkQuote, readMatch } from "../story.mjs";
const text = JSON.parse(readFileSync(process.argv[3], "utf8")), match = readMatch(process.argv[2], text.match);
for (const [item, thought] of Object.entries(text.quotes)) {
  const i = match.items.find((x) => x.index === +item), source = thought ? i.decision.thought : i.event.text;
  checkQuote(text.en.lines[item].map((l) => l[0]).join(" ").replace(/[“”]/g, ""), source, match.seats, item);
  console.log(`${item}: ok`);
}
