// A play from a match: like a story (../story.mjs), who speaks, votes and falls comes from the
// match, and a line that is not in it word for word is refused. Its times follow the voices.
import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { checkQuote, player, readMatch } from "../story.mjs";
import { readWav } from "./sound.mjs";

export function buildPlay(script, data, lang, voices) {
  const match = readMatch(data, script.match);
  const items = new Map(match.items.map((i) => [i.index, i]));
  const say = (t) => (t == null ? undefined : t[lang]);
  const first = Math.min(...script.beats.map((b) => b.item ?? b.items?.[0] ?? Infinity));
  const dead = new Set(match.items.filter((i) => i.index < first && ["player_killed", "player_eliminated", "lover_died", "hunter_shot"].includes(i.event?.type)).map((i) => i.event.target));
  const cast = match.seats.filter((s) => !dead.has(s.seat)).map((s) => player(s, lang));
  let at = 0, liar, victim;
  const beats = script.beats.map((b) => {
    const beat = { ...b, title: say(b.title), at };
    delete beat.translation;
    if (b.type === "line") {
      const item = items.get(b.item), source = b.thought ? item?.decision?.thought : item?.event?.text;
      if (!source) throw new Error(`Item ${b.item} says nothing.`);
      checkQuote(b.quote, source, match.seats, b.item);
      beat.seat = b.thought ? item.decision.actor : item.event.actor;
      if (b.wolf) {
        liar = beat.seat;
        if (!cast.find((p) => p.seat === liar)?.evil) throw new Error(`Item ${b.item}: not a wolf.`);
      }
      const text = lang === "en" ? b.quote : say(b.translation);
      beat.spoken = text.replace(/[[\]*]/g, "");
      const file = voices && join(voices, `${script.match}-${b.item}-${lang}.wav`);
      const wav = file && existsSync(file) ? readWav(file) : null;
      const seconds = wav ? wav.samples.length / wav.rate : text.length / 15;
      const levels = Array.from({ length: Math.ceil(seconds * 30) }, (_, i) => wav ? level(wav, i / 30) : Math.abs(Math.sin(i * 1.1)) * 0.8);
      const from = b.dark ? 0.35 : 0.2;
      beat.voice = { from, seconds, levels, file: wav ? file : undefined };
      beat.chunks = chunks(text, from, seconds);
      beat.seconds = from + seconds + (b.after ?? 0.4);
    } else if (b.type === "votes") {
      const votes = b.items.map((i) => items.get(i).event);
      if (votes.some((v) => v.type !== "vote_cast" || v.target !== votes[0].target)) throw new Error("These votes are not against one player.");
      const end = match.items.find((i) => i.index > b.items.at(-1) && i.event?.type === "player_eliminated").event;
      if (end.target !== votes[0].target) throw new Error("The player voted against is not the one eliminated.");
      Object.assign(beat, { voters: votes.map((v) => v.actor), total: +end.data.votes });
      victim = votes[0].target;
    } else if (b.type === "reveal") beat.seat = match.seats.find((s) => s.name === b.player).seat;
    else if (b.type === "fall" && items.get(b.item)?.event?.type !== "player_eliminated") throw new Error(`Item ${b.item} is not an elimination.`);
    at += beat.seconds;
    return beat;
  });
  return { cast, liar, victim, beats, seconds: at, votes: "votes",
    foot: lang === "fr" ? `AI ARENA · partie #${match.number} · vraies répliques d'IA, traduites` : `AI ARENA · game #${match.number} · real AI lines` };
}

/** Loudness around a time, 0 to 1. */
function level({ samples, rate }, t) {
  const from = Math.floor(t * rate), n = Math.floor(rate / 30);
  let sum = 0;
  for (let i = from; i < from + n; i++) sum += (samples[i] ?? 0) ** 2;
  return Math.min(1, Math.sqrt(sum / n) * 5);
}
/** A line cut in short groups of words, at the time the voice should reach them. */
function chunks(text, from, seconds) {
  const groups = [];
  // A clause at a time, long ones in even parts: never a word alone.
  for (const clause of text.replace(/ (?=[:;?!])/g, "\u00a0").split(/(?<=[:;,.…!?]) /)) {
    const words = clause.split(" "), parts = Math.ceil(words.length / 5);
    for (let i = 0; i < parts; i++) groups.push(words.slice(Math.round((i * words.length) / parts), Math.round(((i + 1) * words.length) / parts)).join(" "));
  }
  const total = groups.join("").length;
  let done = 0;
  return groups.map((g) => { const c = { text: g, from: from + (done / total) * seconds }; done += g.length; return c; });
}
