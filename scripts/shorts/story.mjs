// Turns a story (what to show, by the match's item numbers) into a film ready to draw.
// Who speaks, votes, dies and is what comes from the match, never from the story; a quote
// that is not word for word in the match is refused.
import { readFileSync } from "node:fs";
import { join } from "node:path";

const MODELS = [
  [/^openai:gpt-(.+)$/, "GPT", "openai", (m) => `GPT-${m[1].replace(/-(mini|nano)$/, " $1")}`],
  [/^anthropic:claude-(\w+)-(\d+)-(\d+)/, "Claude", "anthropic", (m) => `Claude ${cap(m[1])} ${m[2]}.${m[3]}`],
  [/^deepseek:deepseek-(\w+)/, "DeepSeek", "deepseek", (m) => `DeepSeek ${cap(m[1])}`],
  [/^gemini:gemini-([\d.]+)-(.+)$/, "Gemini", "gemini", (m) => `Gemini ${m[1]} ${m[2].split("-").map(cap).join(" ")}`],
  [/^mistral:mistral-(.+)$/, "Mistral", "mistral", (m) => `Mistral ${m[1].replace(/-\d{4}$|-latest$/, "").split("-").map(cap).join(" ")}`],
  [/^(?:xai|grok):(.+)$/, "Grok", "xai", (m) => cap(m[1])],
  [/^(?:qwen):(.+)$/, "Qwen", "qwen", (m) => cap(m[1])],
  [/^(?:llama|meta):(.+)$/, "Llama", "llama", (m) => cap(m[1])],
];
const ROLES = {
  Werewolf: ["Werewolf", "Loup-garou"], Villager: ["Villager", "Villageois"], Seer: ["Seer", "Voyante"], Doctor: ["Doctor", "Docteur"],
  Witch: ["Witch", "Sorcière"], Hunter: ["Hunter", "Chasseur"], Fox: ["Fox", "Renard"], Crow: ["Crow", "Corbeau"], Elder: ["Elder", "Ancien"],
  Cupid: ["Cupid", "Cupidon"], Idiot: ["Idiot", "Idiot du village"], LittleGirl: ["Little Girl", "Petite fille"],
};
function cap(s) {
  return s.charAt(0).toUpperCase() + s.slice(1);
}

export function readMatch(data, number) {
  const found = JSON.parse(readFileSync(join(data, "matches.json"), "utf8")).find((m) => m.number === number);
  if (!found) throw new Error(`Match #${number} is not in ${data}.`);
  return JSON.parse(readFileSync(join(data, "matches", `${found.id}.json`), "utf8"));
}

/** The film of a story in a language: scenes with their texts, players and times (seconds). */
export function buildFilm(story, match, lang) {
  const items = new Map(match.items.map((i) => [i.index, i]));
  const players = new Map(match.seats.map((s) => [s.seat, player(s, lang)]));
  const say = (text) => (text == null ? undefined : typeof text === "string" ? text : (text[lang] ?? fail(`no "${lang}" text: ${JSON.stringify(text)}`)));
  const event = (index, ...types) => {
    const e = items.get(index)?.event;
    if (!e || (types.length > 0 && !types.includes(e.type))) fail(`item ${index} is not ${types.join(" or ") || "an event"}`);
    return e;
  };
  const seat = (name) => {
    const s = match.seats.find((x) => x.name === name) ?? fail(`no player ${name}`);
    return players.get(s.seat);
  };

  const scenes = story.scenes.map((scene) => {
    const base = { type: scene.type, night: !!scene.night, title: say(scene.title), sub: say(scene.sub), seconds: scene.seconds, sound: scene.sound };
    switch (scene.type) {
      case "hook":
      case "punch":
        return { ...base, players: (scene.players ?? []).map(seat), wolf: scene.wolf ? seat(scene.wolf).seat : undefined };
      case "cast":
        return { ...base, players: scene.players.map((p) => ({ ...seat(p.name), note: say(p.note), tag: say(p.tag) })) };
      case "attack": {
        const kill = event(scene.kill, "wolves_chose_victim", "wolf_vote");
        const save = event(scene.save, "doctor_protected");
        if (kill.target !== save.target) fail("the player attacked is not the one protected");
        const wolf = event(scene.wolf, "wolf_vote");
        return { ...base, wolf: players.get(wolf.actor), target: players.get(kill.target), doctor: players.get(save.actor) };
      }
      case "quote": {
        const item = items.get(scene.item) ?? fail(`no item ${scene.item}`);
        const source = scene.thought ? item.decision?.thought : item.event?.text;
        const actor = scene.thought ? item.decision?.actor : item.event?.actor;
        if (!source || actor == null) fail(`item ${scene.item} says nothing`);
        checkQuote(scene.quote, source, match.seats, scene.item);
        const text = lang === "en" ? scene.quote : (scene.translation?.[lang] ?? fail(`quote ${scene.item} has no "${lang}" translation`));
        const kind = scene.thought ? "thought" : item.event.type === "wolf_message" ? "wolves" : "speech";
        return { ...base, kind, player: players.get(actor), words: words(text) };
      }
      case "vote": {
        const votes = scene.items.map((i) => event(i, "vote_cast"));
        const all = match.items.filter((i) => i.event?.type === "vote_cast" && i.event.round === votes[0].round && i.event.phase === votes[0].phase);
        const targets = scene.targets.map((name) => seat(name));
        const sides = targets.map((t) => ({ target: t, voters: votes.filter((v) => v.target === t.seat).map((v) => players.get(v.actor)) }));
        // Every vote for a player shown is shown: a tally is never cut in someone's favour.
        for (const side of sides)
          if (all.filter((i) => i.event.target === side.target.seat).length !== side.voters.length) fail(`votes against ${side.target.name} are missing`);
        // What weighs more than a vote is said: the mayor's counts double, the Crow's mark counts two.
        const before = match.items.filter((i) => i.event && i.index < scene.items[0]).map((i) => i.event);
        const mayor = before.findLast((e) => e.type === "mayor_elected" || e.type === "mayor_appointed")?.target;
        const mark = before.findLast((e) => e.type === "crow_marked" && e.round === votes[0].round)?.target;
        for (const side of sides) {
          side.total = side.voters.length + (side.voters.some((v) => v.seat === mayor) ? 1 : 0) + (side.target.seat === mark ? 2 : 0);
          side.voters = side.voters.map((v) => (v.seat === mayor ? { ...v, full: `${v.full} ×2` } : v));
          if (side.target.seat === mark) side.voters.unshift({ icon: "role-crow.png", full: lang === "fr" ? "Marque du Corbeau +2" : "Crow's mark +2" });
        }
        const end = match.items.find((i) => i.index > scene.items.at(-1) && ["player_eliminated", "vote_tied"].includes(i.event?.type))?.event;
        if (end?.type === "vote_tied" ? new Set(sides.map((x) => x.total)).size !== 1 : sides.find((x) => x.target.seat === end?.target)?.total !== +end?.data?.votes)
          fail(`the votes shown do not add up to the match's (${sides.map((x) => x.total)})`);
        return { ...base, sides, after: say(scene.after) };
      }
      case "out": {
        const e = event(scene.item, "player_eliminated", "player_killed");
        return { ...base, player: players.get(e.target) };
      }
      case "end":
        return { ...base, channel: story.channel };
      default:
        return fail(`unknown scene ${scene.type}`);
    }
  });

  let at = 0;
  for (const scene of scenes) {
    scene.at = at;
    if (scene.words) {
      // Words come at a reading pace, then stay long enough to be read again.
      scene.pace = 0.15;
      scene.seconds ??= Math.max(3, 0.5 + scene.words.length * scene.pace + 1.4);
    }
    scene.seconds ??= 3;
    at += scene.seconds;
  }
  return { lang, number: match.number, translated: lang !== "en", seconds: at, scenes };

  function fail(message) {
    throw new Error(`Story of match #${match.number}: ${message}`);
  }
}

export function player(s, lang) {
  const [name, icon, full] = (() => {
    for (const [pattern, short, file, label] of MODELS) {
      const m = pattern.exec(s.model);
      if (m) return [short, file, label(m)];
    }
    return [s.model, "unknown", s.model];
  })();
  return { seat: s.seat, name, full, icon: `ai-${icon}.png`, role: ROLES[s.role]?.[lang === "fr" ? 1 : 0] ?? s.role,
    roleIcon: `role-${s.role.toLowerCase()}.png`, evil: s.role === "Werewolf" };
}

/**
 * The quote, its *highlights* aside, must be in the text word for word. "[DeepSeek]" stands
 * for the name in the match of a player DeepSeek plays; "…" for words left out.
 */
export function checkQuote(quote, source, seats, item) {
  const flat = (t) => t.replace(/[’‘]/g, "'").replace(/\s*—\s*/g, "—").replace(/\s+/g, " ").trim();
  const escape = (t) => t.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  const pattern = flat(quote.replaceAll("*", ""))
    .split("…").map((part) => part.trim()).filter(Boolean)
    .map((part) => part.split(/(\[[^\]]+\])/).map((bit) => {
      if (!bit.startsWith("[")) return escape(bit);
      const names = seats.filter((s) => player(s, "en").name === bit.slice(1, -1)).map((s) => escape(s.name));
      if (names.length === 0) throw new Error(`Quote ${item}: nobody is played by ${bit}.`);
      return `(?:${names.join("|")})`;
    }).join("")).join(".*");
  // Whole words only, at both ends: "not a wolf" is never cut to "a wolf" in the middle of a word.
  if (!new RegExp(`(?<!\\w)${pattern}(?!\\w)`).test(flat(source)))
    throw new Error(`Quote ${item} is not in the match.\n  quote:  ${quote}\n  source: ${source}`);
}

/** Words of a text; those between * are the ones to light up. */
function words(text) {
  let on = false;
  return text.replace(/ (?=[:;?!»])/g, "\u00a0").split(/[ \n]+/).map((w) => {
    if (w.startsWith("*")) on = true;
    const word = { text: w.replaceAll("*", ""), key: on };
    if (/\*[^\w]*$/.test(w) && !/^\*[^*]*$/.test(w)) on = false;
    return word;
  });
}
