// "Dossier d'enquête": photos pinned on a board, typed statements, marker and stamps.
import { T, anim, foot, img, rich, spoken } from "../film.js";
export const css = `
  .casefile { color:#221c16; font-family:Typed; background:#5a3f28; }
  .casefile .board { position:absolute; inset:0; background:radial-gradient(circle at 50% 40%, transparent 35%, rgba(0,0,0,.62)), repeating-radial-gradient(circle at 17% 31%, #a87a4d 0 3px, #9c6f44 3px 7px, #ab8053 7px 11px); }
  .casefile .paper { background:#f1e8d3; box-shadow:0 26px 50px rgba(0,0,0,.5); padding:70px 56px; position:relative; width:100%; }
  .casefile h1 { font-weight:400; font-size:98px; line-height:1.18; } .casefile h2 { font-weight:400; font-size:56px; line-height:1.3; margin-top:32px; }
  .casefile em { font-style:normal; background:linear-gradient(transparent 12%, #ffe04a 12% 86%, transparent 86%); box-decoration-break:clone; -webkit-box-decoration-break:clone; padding:0 8px; }
  .casefile .photo { background:#fff; padding:22px 22px 14px; box-shadow:0 18px 36px rgba(0,0,0,.45); display:inline-block; position:relative; text-align:center; font-size:46px; color:#222; }
  .casefile .photo > div:first-child { background:#39424e; display:grid; place-items:center; }
  .casefile .photo::before { content:""; position:absolute; left:50%; top:-20px; width:42px; height:42px; margin-left:-21px; border-radius:50%; background:radial-gradient(circle at 35% 30%, #ff8a8a, #c3101f 60%); box-shadow:0 8px 8px rgba(0,0,0,.4); z-index:3; }
  .casefile .stamp { color:#c3101f; border:12px solid #c3101f; font:900 92px Inter; padding:8px 30px; letter-spacing:2px; background:rgba(241,232,211,.85); }
  .casefile .kind { font-size:42px; color:#fff; background:#221c16; display:inline-block; padding:12px 24px 6px; margin-bottom:30px; }
  .casefile .thought .kind { background:#6b46c9; } .casefile .wolves .kind { background:#b31324; }
  .casefile .say { font-size:70px; line-height:1.4; text-align:left; }
  .casefile .string { height:10px; background:#d3182a; box-shadow:0 8px 8px rgba(0,0,0,.4); }
`;
const photo = (p, size, turn, extra = "", under = p.name) => `<div class="photo" style="transform:rotate(${turn}deg)"><div style="width:${size}px;height:${size}px">${img(p.icon, Math.round(size * 0.72), extra)}</div><div style="padding-top:18px">${under}</div></div>`;
const stamp = (text, at, turn = -9) => `<div style="transform:rotate(${turn}deg);display:inline-block"><div class="stamp" style="${anim("slam", at, 0.22)}">${text}</div></div>`;
export function html(film) {
  const t = T[film.lang];
  return film.scenes.map((s) => {
    const at = s.at;
    const paper = (inside, extra = "") => `<div class="paper" data-text style="${extra}">${inside}</div>`;
    let body = "";
    switch (s.type) {
      case "hook":
        body = `<div style="display:flex;gap:50px;margin-bottom:70px">${s.players.map((p, i) => photo(p, 330, i ? 5 : -6)).join("")}</div>${paper(`<h1 data-fit="560">${rich(s.title)}</h1><h2 style="${anim("in", at + 0.8)}">${rich(s.sub)}</h2>`)}`;
        break;
      case "cast":
        body = paper(`<h1 style="font-size:84px">${rich(s.title)}</h1>${s.players.map((p, i) => `<div style="display:flex;gap:44px;align-items:center;text-align:left;margin-top:60px;${anim("up", at + 0.6 + i * 0.7)}">${photo(p, 220, i ? 4 : -4)}<h2 style="margin:0">${p.evil ? `<span style="color:#c3101f">${p.role}</span>` : `<span style="color:#1c7a38">${p.role}</span>`}<br>${p.note}</h2></div>`).join("")}`);
        break;
      case "attack":
        body = `${paper(`<h1 style="font-size:80px">${rich(s.title)}</h1>`)}<div style="display:flex;align-items:center;margin:60px 0">${photo(s.wolf, 280, -5)}<div class="string" style="width:150px;margin:0 -20px;z-index:4;transform-origin:left;${anim("in", at + 0.8)}"></div><div style="${anim("shake", at + 1, 0.4)}">${photo(s.target, 280, 4)}</div></div>
          <div style="display:flex;gap:30px;align-items:center;${anim("up", at + 1.8)}">${photo(s.doctor, 190, -4)}${paper(`<h2 style="margin:0">${rich(s.sub)}</h2>`, "padding:40px;")}</div>`;
        break;
      case "quote":
        body = `<div style="${anim("pop", at, 0.3)};margin-bottom:-36px;z-index:2;position:relative">${photo(s.player, 320, -4)}</div>${paper(`<div class="${s.kind}">${s.title ? `<h2 style="margin:0 0 24px">${rich(s.title)}</h2>` : ""}<div class="kind">${t[s.kind]}</div><div class="say" data-fit="520">${spoken(s, at + 0.4, "in", 0.03)}</div></div>`, `padding-top:80px;${anim("up", at, 0.3)}`)}`;
        break;
      case "punch":
        body = `<div style="display:flex;gap:40px;margin-bottom:70px;${anim("zoom", at, s.seconds, "linear")}">${s.players.map((p, i) => photo(p, s.players.length > 1 ? 340 : 460, i ? 5 : -4)).join("")}</div>${paper(`<h1 data-fit="560">${rich(s.title)}</h1>`, anim("slam", at, 0.25))}`;
        break;
      case "vote":
        body = paper(`<h1 style="font-size:84px">${rich(s.title)}</h1><div style="display:flex;gap:30px;margin-top:50px">${s.sides.map((side, k) => `<div style="flex:1">${photo(side.target, 210, k ? 4 : -4, "", `${side.target.name}${film.lang === "fr" ? " " : ""}: ${side.total}`)}
          ${side.voters.map((v, i) => `<div style="display:flex;align-items:center;gap:20px;margin-top:20px;line-height:1.05;font-size:${s.sides.length > 1 ? 40 : 56}px;text-align:left;justify-content:center;${anim("slam", at + 0.6 + i * 0.45 + k * 0.2, 0.2)}"><span style="background:#39424e;padding:8px">${img(v.icon, 70)}</span><span>${v.full}</span><b style="color:#c3101f;font:900 60px Inter">✗</b></div>`).join("")}</div>`).join("")}</div>${s.after ? `<div style="margin-top:50px">${stamp(s.after, at + s.seconds - 1.9, -4)}</div>` : ""}`);
        break;
      case "out":
        body = `<div style="position:relative">${photo(s.player, 460, -3, "filter:grayscale(1);")}<div style="position:absolute;left:-110px;right:-110px;top:200px;text-align:center">${stamp(t.out, at + 0.35)}</div></div><div style="height:70px"></div>${paper(`<h1>${rich(s.title)}</h1><h2 style="${anim("in", at + 1.1)}"><em>${rich(s.sub)}</em></h2>`)}`;
        break;
      case "end":
        body = `${paper(`<h1>${rich(s.title)}</h1><h2>AI ARENA</h2>`)}<div style="margin-top:70px;background:#9146ff;color:#fff;font:800 56px Inter;padding:26px 44px;${anim("pop", at + 0.6)}" data-text>${rich(s.sub)}</div>`;
    }
    return `<div class="scene" data-at="${at}" data-to="${at + s.seconds}"><div class="board"></div><div class="safe">${body}</div></div>`;
  }).join("") + `<div class="foot" style="opacity:.85">${foot(film)}</div>`;
}
