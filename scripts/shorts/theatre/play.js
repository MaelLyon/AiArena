// A play: what both stages (pixel art, 3D) share: the clock, the lines said and their subtitles.
const view = new URLSearchParams(location.search).get("view");
const play = await (await fetch("/play.json")).json();
document.documentElement.style.setProperty("--font", view === "retro" ? "Pixel" : "Anton");
await Promise.all([document.fonts.load("40px Pixel"), document.fonts.load("40px Anton")]);
const picture = async (file) => { const i = new Image(); i.src = `/web/public/pixel/${file}`; await i.decode(); return i; };
const pictures = {};
for (const file of new Set([...play.cast.flatMap((p) => [p.icon, p.roleIcon]), "role-werewolf.png", "icon-death.png", "icon-vote.png"])) pictures[file] = await picture(file);
const stage = await (await import(`./${view}.js`)).open(document.getElementById("stage"), play, pictures);
const [text, title, foot] = ["text", "title", "foot"].map((id) => document.getElementById(id));
foot.textContent = play.foot;

window.draw = (t) => {
  const beat = play.beats.findLast((b) => t >= b.at) ?? play.beats[0];
  const local = t - beat.at, k = local / beat.seconds;
  // How loud the player speaks now: its mouth and its body follow it.
  const loud = beat.voice && local >= beat.voice.from ? (beat.voice.levels[Math.floor((local - beat.voice.from) * 30)] ?? 0) : 0;
  stage.draw({ t, beat, local, k, loud });
  text.className = beat.thought ? "thought" : "";
  if (beat.type === "line") {
    // A few words at a time, in time with the voice.
    const chunk = beat.chunks.findLast((c) => local >= c.from);
    text.textContent = chunk && local < beat.voice.from + beat.voice.seconds + 0.5 ? chunk.text : "";
  } else text.textContent = "";
  const shown = beat.type === "votes" ? (k > 0.72 ? `${beat.total} ${play.votes}` : "") : beat.type === "end" ? "AI ARENA" : beat.title && local > (beat.type === "reveal" ? 0.55 : 0.1) ? beat.title : "";
  title.textContent = shown;
  title.style.top = beat.type === "end" ? "760px" : "250px";
  title.style.transform = beat.type === "reveal" ? `scale(${1 + 0.9 * Math.exp(-14 * Math.max(0, local - 0.55))})` : "";
};
window.draw(0);
window.playReady = true;
