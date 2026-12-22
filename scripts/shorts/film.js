// Draws a film at any time: every animation is a CSS one placed on the film's clock, so a
// frame is the same whatever the speed of the machine that films it.
export const T = {
  en: { thought: "Secret thought", speech: "Says to everyone", wolves: "Wolves' private chat", real: "real AI quotes", match: "game", translated: "",
    votes: "votes", secret: "secretly", group: "The village", players: "8 AIs online", out: "ELIMINATED", next: "Next day", night: "Night", file: "Case file", attacked: "attacked", saves: "protects it", votesFor: "votes against" },
  fr: { thought: "Pensée secrète", speech: "Dit à tout le monde", wolves: "Chat privé des loups", real: "vraies répliques d'IA", match: "partie", translated: " · traduites de l'anglais",
    votes: "votes", secret: "en secret", group: "Le village", players: "8 IA en ligne", out: "ÉLIMINÉ", next: "Le lendemain", night: "Nuit", file: "Dossier", attacked: "attaqué", saves: "le protège", votesFor: "vote contre" },
};
export const img = (file, size, extra = "") => `<img src="/web/public/pixel/${file}" style="width:${size}px;height:${size}px;${file === "role-crow.png" ? "background:#cfd6e6;border-radius:50%;" : ""}${extra}">`;
/** An animation on the film's clock, starting at a time in seconds. */
export const anim = (name, at, seconds = 0.4, ease = "cubic-bezier(.2,.8,.3,1)") => `animation:${name} ${seconds}s ${ease} ${at.toFixed(3)}s both;`;
// Never a line that starts with ":" or cuts "24 h/24".
const escape = (t) => t.replace(/ (?=[:;?!»]|h\/)/g, "\u00a0").replace(/&/g, "&amp;").replace(/</g, "&lt;");
/** A title, its *highlights* in <em>. */
export const rich = (t) => escape(t ?? "").replace(/\*([^*]+)\*/g, "<em>$1</em>").replace(/loup-garou/gi, '<span style="white-space:nowrap">$&</span>');
/** The words of a quote, one after the other; key ones in <em>. */
export const spoken = (scene, from, name = "in", seconds = 0.12) =>
  scene.words.map((w, i) => `<span style="display:inline-block;${anim(name, from + i * scene.pace, seconds)}">${w.key ? `<em>${escape(w.text)}</em>` : escape(w.text)}</span>`).join(" ");
export const foot = (film) => `AI ARENA · ${T[film.lang].match} #${film.number} · ${T[film.lang].real}${T[film.lang].translated}`;

export async function start(name) {
  const film = await (await fetch("/film.json")).json();
  const root = document.getElementById("film");
  const style = await import(`./styles/${name}.js`);
  const css = document.createElement("style");
  css.textContent = style.css;
  document.head.append(css);
  root.classList.add(name);
  root.innerHTML = style.html(film);
  await document.fonts.ready;
  await Promise.all(["Inter", "Anton", "Pixel", "Typed"].map((f) => document.fonts.load(`40px ${f}`)));
  await Promise.all([...document.images].map((i) => i.decode()));
  // Texts too long for their box get smaller until they fit (measured without their animations).
  root.classList.add("still");
  for (const box of root.querySelectorAll("[data-fit]")) {
    let size = parseFloat(getComputedStyle(box).fontSize);
    while (size > 40 && (box.offsetHeight > +box.dataset.fit || box.scrollWidth > box.clientWidth + 1)) box.style.fontSize = `${(size -= 2)}px`;
  }
  root.classList.remove("still");
  const more = style.ready?.(film, root);
  const scenes = [...root.querySelectorAll(".scene")];
  const animations = document.getAnimations();
  for (const a of animations) a.pause();
  window.draw = (t) => {
    for (const s of scenes) s.style.visibility = t >= +s.dataset.at - 1e-6 && t < +s.dataset.to - 1e-6 ? "visible" : "hidden";
    for (const a of animations) a.currentTime = t * 1000;
    more?.(t);
  };
  /** Texts cut or out of the part of the screen left free, at the time drawn. */
  window.problems = () => [...root.querySelectorAll("[data-text]")].filter((e) => getComputedStyle(e).visibility !== "hidden").flatMap((e) => {
    const r = e.getBoundingClientRect();
    return r.width && (r.left < 30 || r.right > 1050 || r.top < 120 || r.bottom > 1540) ? [`${Math.round(r.left)},${Math.round(r.top)}-${Math.round(r.right)},${Math.round(r.bottom)} ${e.textContent.trim().slice(0, 50)}`] : [];
  });
  window.draw(0);
  window.filmReady = true;
}
