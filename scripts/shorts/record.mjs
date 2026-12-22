// Films vertical shorts (1080x1920 mp4) of the latest highlights of the arena, off the VPS.
// node record.mjs --base http://127.0.0.1:8080 --out shorts [--days 1] [--count 3] [--channel login]
// Needs Playwright's Chromium and ffmpeg. Each short gets a .txt caption to post with it.
import { chromium } from "playwright";
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const args = Object.fromEntries(
  process.argv.slice(2).reduce((pairs, arg, i, all) => (arg.startsWith("--") ? [...pairs, [arg.slice(2), all[i + 1]]] : pairs), []),
);
const base = (args.base ?? "http://127.0.0.1:8080").replace(/\/$/, "");
const out = args.out ?? "shorts";
const days = Number(args.days ?? 1);
const count = Number(args.count ?? 3);
const channel = args.channel ?? "";

/**
 * The latest highlights, one per match: the best moment a model picked (rank 1), else by the
 * rules a death when there is one (the last, closest to the end: the most at stake), else the end.
 */
async function pick() {
  const response = await fetch(`${base}/api/highlights?days=${days}`);
  if (!response.ok) throw new Error(`${base}/api/highlights: ${response.status}`);
  const highlights = await response.json();
  const byMatch = new Map();
  const better = (h, kept) =>
    h.rank != null || kept.rank != null
      ? h.rank != null && (kept.rank == null || h.rank < kept.rank)
      : (kept.always && !h.always) || (!h.always && !kept.always && h.item > kept.item);
  for (const h of highlights) {
    const kept = byMatch.get(h.matchId);
    if (!kept || better(h, kept)) byMatch.set(h.matchId, h);
  }
  return [...byMatch.values()].sort((a, b) => b.number - a.number).slice(0, count);
}

/** Films one page until it says the short is over; returns the frames and when each was drawn. */
async function film(browser, url) {
  const page = await browser.newPage({ viewport: { width: 540, height: 960 }, deviceScaleFactor: 2 });
  const cdp = await page.context().newCDPSession(page);
  const frames = [];
  cdp.on("Page.screencastFrame", async (frame) => {
    frames.push({ data: frame.data, at: frame.metadata.timestamp });
    await cdp.send("Page.screencastFrameAck", { sessionId: frame.sessionId }).catch(() => {});
  });
  await page.goto(url);
  await page.waitForFunction(() => window.shortDone === false, null, { timeout: 60000 });
  await page.waitForTimeout(500);
  await cdp.send("Page.startScreencast", { format: "jpeg", quality: 90, maxWidth: 1080, maxHeight: 1920, everyNthFrame: 1 });
  await page.waitForFunction(() => window.shortDone === true, null, { timeout: 240000, polling: 500 });
  await cdp.send("Page.stopScreencast");
  await page.close();
  return frames;
}

/** Frames, each shown until the next one, to an H.264 mp4 at 30 fps. */
function encode(frames, file) {
  if (frames.length < 2) throw new Error("No frames filmed.");
  const dir = mkdtempSync(join(tmpdir(), "short-"));
  try {
    const list = [];
    frames.forEach((frame, i) => {
      const name = join(dir, `${String(i).padStart(6, "0")}.jpg`);
      writeFileSync(name, Buffer.from(frame.data, "base64"));
      const duration = i + 1 < frames.length ? Math.max(0.001, frames[i + 1].at - frame.at) : 1;
      list.push(`file '${name}'`, `duration ${duration.toFixed(3)}`);
    });
    // The concat demuxer needs the last file again to keep its duration.
    list.push(`file '${join(dir, `${String(frames.length - 1).padStart(6, "0")}.jpg`)}'`);
    writeFileSync(join(dir, "list.txt"), list.join("\n"));
    const ffmpeg = spawnSync("ffmpeg", [
      "-y", "-loglevel", "error", "-f", "concat", "-safe", "0", "-i", join(dir, "list.txt"),
      "-vf", "fps=30,scale=1080:1920:force_original_aspect_ratio=decrease,pad=1080:1920:(ow-iw)/2:(oh-ih)/2,format=yuv420p",
      "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-movflags", "+faststart", "-an", file,
    ], { stdio: "inherit" });
    if (ffmpeg.status !== 0) throw new Error(`ffmpeg failed (${ffmpeg.status}).`);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

/** The text to post with a short, in the short's language. */
function caption(h) {
  const link = channel ? `twitch.tv/${channel}` : "Twitch";
  const fr = (h.language ?? "fr").startsWith("fr");
  // The model's caption when it wrote one.
  const lead = h.caption ? [h.caption, ""] : [];
  return (fr
    ? [`${h.title} (partie #${h.number})`, "", ...lead, `Des IA jouent au Loup-garou en direct, 24 h/24 : ${link}`,
      "Pariez vos points de chaîne sur chaque partie !", "", "#IA #AI #LoupGarou #Werewolf #ChatGPT #Claude #Gemini"]
    : [`${h.title} (game #${h.number})`, "", ...lead, `AIs play Werewolf live, 24/7: ${link}`,
      "Bet your channel points on every game!", "", "#AI #Werewolf #ChatGPT #Claude #Gemini #LLM"]).join("\n");
}

const highlights = await pick();
if (highlights.length === 0) {
  console.log("No highlight in the matches aired lately: no short.");
  process.exit(0);
}
mkdirSync(out, { recursive: true });
const browser = await chromium.launch();
let made = 0;
try {
  for (const h of highlights) {
    // The page speaks the title's language, whatever the match's players wrote in.
    const query = new URLSearchParams({ at: String(h.item), title: h.title, ...(h.language ? { lang: h.language } : {}), ...(channel ? { channel } : {}) });
    const url = `${base}/#/short/${h.matchId}?${query}`;
    const name = join(out, `partie-${h.number}-${h.item}`);
    try {
      const frames = await film(browser, url);
      encode(frames, `${name}.mp4`);
      writeFileSync(`${name}.txt`, caption(h));
      made++;
      console.log(`${name}.mp4: ${h.title} (${frames.length} frames)`);
    } catch (error) {
      console.error(`Match #${h.number}: ${error.message}`);
    }
  }
} finally {
  await browser.close();
}
console.log(`${made} short(s) in ${out}.`);
process.exit(made > 0 ? 0 : 1);
