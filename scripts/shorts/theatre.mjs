// Plays a scene of a match with voices, on the stage chosen, off the VPS (see README.md).
// node theatre.mjs --data <shorts-data> --play plays/x.json --view retro|3d [--lang fr] [--voices folder] [--out out] [--check]
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { dirname, extname, join, normalize, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { buildPlay } from "./theatre/script.mjs";
import { playSound } from "./theatre/sound.mjs";

const { chromium } = createRequire(import.meta.url)("playwright");
const args = {};
process.argv.slice(2).forEach((a, i, all) => a.startsWith("--") && (args[a.slice(2)] = all[i + 1]?.startsWith("--") ? true : (all[i + 1] ?? true)));
const here = dirname(fileURLToPath(import.meta.url)), repo = resolve(here, "../..");
const FPS = 30, view = args.view ?? "retro", lang = args.lang ?? "fr", out = resolve(args.out ?? join(here, "out"));
const script = JSON.parse(readFileSync(args.play, "utf8"));
const play = buildPlay(script, args.data, lang, args.voices);
if (args.lines) {
  console.log(JSON.stringify(play.beats.filter((b) => b.type === "line").map((b) => ({ item: b.item, seat: b.seat, thought: !!b.thought, dark: !!b.dark, text: b.spoken }))));
  process.exit(0);
}
const name = join(out, `${script.match}-${script.slug}-${view}-${lang}`);
mkdirSync(out, { recursive: true });
const TYPES = { ".html": "text/html", ".js": "text/javascript", ".png": "image/png", ".woff2": "font/woff2" };
const server = createServer((request, response) => {
  const path = normalize(decodeURIComponent(new URL(request.url, "http://x").pathname));
  try {
    response.writeHead(200, { "content-type": TYPES[extname(path)] ?? "application/json" }).end(path === "/play.json" ? JSON.stringify(play) : readFileSync(join(repo, path)));
  } catch {
    response.writeHead(404).end();
  }
}).listen(0, "127.0.0.1");
await new Promise((done) => server.once("listening", done));
const browser = await chromium.launch({ args: ["--use-angle=swiftshader", "--enable-unsafe-swiftshader"] });
const temp = mkdtempSync(join(tmpdir(), "play-"));
const ffmpeg = (options) => { if (spawnSync("ffmpeg", ["-y", "-loglevel", "error", ...options], { stdio: "inherit" }).status !== 0) throw new Error("ffmpeg failed"); };
try {
  const times = args.check
    ? play.beats.flatMap((b) => (b.type === "line" ? [0.3, 0.8] : b.type === "votes" ? [0.2, 0.9] : [0.6]).map((k) => b.at + k * b.seconds))
    : Array.from({ length: Math.round(play.seconds * FPS) }, (_, f) => f / FPS);
  let next = 0;
  await Promise.all(Array.from({ length: args.check ? 1 : 4 }, async () => {
    const page = await browser.newPage({ viewport: { width: 1080, height: 1920 } });
    page.on("pageerror", (e) => console.error(e.message));
    page.on("console", (m) => m.type() === "error" && console.error(m.text()));
    await page.goto(`http://127.0.0.1:${server.address().port}/scripts/shorts/theatre/page.html?view=${view}`);
    await page.waitForFunction(() => window.playReady, null, { timeout: 40000 });
    for (let i = next++; i < times.length; i = next++) {
      await page.evaluate((t) => window.draw(t), times[i]);
      await page.screenshot({ path: join(temp, `${String(i).padStart(5, "0")}.jpg`), type: "jpeg", quality: 92 });
    }
  }));
  const frames = ["-framerate", args.check ? "1" : String(FPS), "-i", join(temp, "%05d.jpg")];
  if (args.check) ffmpeg([...frames, "-vf", `scale=324:-1,tile=6x${Math.ceil(times.length / 6)}:padding=6`, "-frames:v", "1", `${name}.jpg`]);
  else {
    writeFileSync(join(temp, "sound.wav"), playSound(play));
    ffmpeg([...frames, "-i", join(temp, "sound.wav"), "-c:v", "libx264", "-pix_fmt", "yuv420p", "-preset", "medium", "-crf", "20", "-c:a", "aac", "-b:a", "160k", "-shortest", "-movflags", "+faststart", `${name}.mp4`]);
  }
  console.log(`${name}.${args.check ? "jpg" : "mp4"} (${play.seconds.toFixed(1)} s)`);
} finally {
  await browser.close();
  server.close();
  rmSync(temp, { recursive: true, force: true });
}
