// Makes the vertical video (1080x1920 mp4) of a story, off the VPS.
// node render.mjs --data <folder of the "shorts-data" branch> --story stories/x.json
//   [--style trailer|chat|retro|casefile] [--lang fr|en] [--out out] [--check]
// --check: no video, only a contact sheet (one picture a scene) and the texts out of bounds.
import { spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { createServer } from "node:http";
import { createRequire } from "node:module";
import { cpus, tmpdir } from "node:os";
import { dirname, extname, join, normalize, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { soundtrack } from "./sound.mjs";
import { buildFilm, readMatch } from "./story.mjs";

const { chromium } = createRequire(import.meta.url)("playwright");
const args = {};
process.argv.slice(2).forEach((a, i, all) => a.startsWith("--") && (args[a.slice(2)] = all[i + 1]?.startsWith("--") ? true : (all[i + 1] ?? true)));
const here = dirname(fileURLToPath(import.meta.url)), repo = resolve(here, "../..");
const FPS = 30, style = args.style ?? "trailer", lang = args.lang ?? "fr", out = resolve(args.out ?? join(here, "out"));
const story = JSON.parse(readFileSync(args.story, "utf8"));
const film = buildFilm(story, readMatch(args.data, story.match), lang);
const name = join(out, `${story.match}-${story.slug}-${style}-${lang}`);
mkdirSync(out, { recursive: true });

const TYPES = { ".html": "text/html", ".js": "text/javascript", ".png": "image/png", ".woff2": "font/woff2" };
const server = createServer((request, response) => {
  const path = normalize(decodeURIComponent(new URL(request.url, "http://x").pathname));
  try {
    const body = path === "/film.json" ? JSON.stringify(film) : readFileSync(join(repo, path));
    response.writeHead(200, { "content-type": TYPES[extname(path)] ?? "application/json" }).end(body);
  } catch {
    response.writeHead(404).end();
  }
}).listen(0, "127.0.0.1");
await new Promise((done) => server.once("listening", done));
const browser = await chromium.launch();
const temp = mkdtempSync(join(tmpdir(), "short-"));
try {
  const open = async () => {
    const page = await browser.newPage({ viewport: { width: 1080, height: 1920 } });
    page.on("pageerror", (e) => console.error(e.message));
    await page.goto(`http://127.0.0.1:${server.address().port}/scripts/shorts/page.html?style=${style}`);
    await page.waitForFunction(() => window.filmReady, null, { timeout: 20000 });
    return page;
  };
  const shoot = async (page, t, file) => {
    await page.evaluate((time) => window.draw(time), t);
    await page.screenshot({ path: file, type: "jpeg", quality: 92 });
  };
  if (args.check) {
    const page = await open();
    for (const [i, s] of film.scenes.entries()) {
      await shoot(page, s.at + s.seconds - 0.1, join(temp, `${String(i).padStart(2, "0")}.jpg`));
      for (const p of await page.evaluate(() => window.problems())) console.log(`scene ${i} (${s.type}): ${p}`);
    }
    run(["-framerate", "1", "-i", join(temp, "%02d.jpg"), "-vf", `scale=360:-1,tile=6x${Math.ceil(film.scenes.length / 6)}:padding=8`, "-frames:v", "1", `${name}.jpg`]);
    console.log(`${name}.jpg (${film.seconds.toFixed(1)} s)`);
  } else {
    const frames = Math.round(film.seconds * FPS), workers = Math.max(1, Math.min(4, cpus().length));
    let next = 0;
    await Promise.all(Array.from({ length: workers }, async () => {
      const page = await open();
      for (let f = next++; f < frames; f = next++) await shoot(page, f / FPS, join(temp, `${String(f).padStart(5, "0")}.jpg`));
    }));
    writeFileSync(join(temp, "sound.wav"), soundtrack(film, style));
    run(["-framerate", String(FPS), "-i", join(temp, "%05d.jpg"), "-i", join(temp, "sound.wav"), "-vf", "format=yuv420p", "-c:v", "libx264", "-preset", "medium", "-crf", "20",
      "-c:a", "aac", "-b:a", "160k", "-shortest", "-movflags", "+faststart", `${name}.mp4`]);
    console.log(`${name}.mp4 (${film.seconds.toFixed(1)} s)`);
  }
} finally {
  await browser.close();
  server.close();
  rmSync(temp, { recursive: true, force: true });
}
function run(options) {
  const done = spawnSync("ffmpeg", ["-y", "-loglevel", "error", ...options], { stdio: "inherit" });
  if (done.status !== 0) throw new Error(`ffmpeg failed (${done.status}).`);
}
