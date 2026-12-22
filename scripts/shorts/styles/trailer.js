// "Bande-annonce": black, huge condensed words, one idea a screen.
import { T, anim, foot, img, rich, spoken } from "../film.js";
export const css = `
  .trailer { background:#050507; color:#fff; font-family:Anton; text-transform:uppercase; }
  .trailer .glow { position:absolute; inset:0; }
  .trailer h1 { font-weight:400; font-size:150px; line-height:1.12; letter-spacing:.5px; }
  .trailer h2 { font-weight:400; font-size:72px; line-height:1.25; color:#d8d8e2; margin-top:44px; }
  .trailer em { font-style:normal; color:#ff3b4a; }
  .trailer h2 em { color:#ffd23f; }
  .trailer .who { font-size:88px; line-height:1.2; margin-top:24px; }
  .trailer .label { display:inline-block; font-size:42px; padding:10px 28px; margin:18px 0 50px; letter-spacing:2px; background:#fff; color:#000; }
  .trailer .thought .label { background:#8d6bff; color:#fff; } .trailer .wolves .label { background:#ff3b4a; color:#fff; }
  .trailer .say { font-size:108px; line-height:1.2; }
  .trailer .thought .say em { color:#b9a2ff; } .trailer .speech .say em { color:#ffd23f; }
  .trailer .row { display:flex; gap:60px; justify-content:center; align-items:center; }
  .trailer .card { font-size:80px; line-height:1.25; margin-top:56px; display:flex; align-items:center; gap:44px; text-align:left; width:100%; }
  .trailer .card small { display:block; font-size:46px; color:#b8b8c6; } .trailer .bad { color:#ff3b4a; }
`;
const RED = "rgba(255,30,50,.42)", BLUE = "rgba(60,110,255,.38)", VIOLET = "rgba(125,80,255,.45)", GOLD = "rgba(255,180,40,.3)";
export function html(film) {
  const t = T[film.lang];
  return film.scenes.map((s) => {
    const at = s.at, glow = (c) => `<div class="glow" style="background:radial-gradient(900px 900px at 47% 42%, ${c}, transparent 72%);${anim("zoom", at, s.seconds, "linear")}"></div>`;
    const title = (size) => `<h1 data-text data-fit="760" style="${size ? `font-size:${size}px;` : ""}${anim("slam", at + 0.05, 0.3)}">${rich(s.title)}</h1>`;
    const sub = (d = 0.8) => (s.sub ? `<h2 data-text style="${anim("up", at + d)}">${rich(s.sub)}</h2>` : "");
    let body = "", color = RED;
    switch (s.type) {
      case "hook":
        body = `<div class="row" style="margin-bottom:60px">${s.players.map((p, i) => `<div style="${at ? anim("pop", at + 0.05 + i * 0.15) : ""}">${img(p.icon, 300)}</div>`).join("")}</div>
          <h1 data-text data-fit="760" style="font-size:176px">${rich(s.title)}</h1>${sub(0.9)}`;
        break;
      case "cast":
        color = BLUE;
        body = `${title(116)}${s.players.map((p, i) => `<div class="card" data-text style="${anim("up", at + 0.7 + i * 0.7)}">${img(p.icon, 210)}<div>${p.name} = <span class="${p.evil ? "bad" : ""}" style="display:inline-block;${p.evil ? "" : "color:#5ddc82"}">${p.role}</span><small>${p.note}</small></div></div>`).join("")}`;
        break;
      case "attack":
        color = BLUE;
        body = `${title(112)}<div class="row" style="margin-top:70px"><div style="${anim("pop", at + 0.4)}">${img(s.wolf.icon, 230)}</div><div style="font-size:150px;color:#ff3b4a;${anim("slam", at + 0.8)}">→</div>
          <div style="position:relative;${anim("shake", at + 1.0, 0.5)}">${img(s.target.icon, 230)}<div style="position:absolute;right:-50px;bottom:-60px;${anim("slam", at + 2)}">${img(s.doctor.icon, 150)}</div></div></div>${sub(2.1)}`;
        break;
      case "quote":
        color = { thought: VIOLET, speech: GOLD, wolves: RED }[s.kind];
        body = `<div class="${s.kind}">${s.title ? `<h2 data-text style="margin:0 0 40px;color:#ffd23f;${anim("in", at)}">${rich(s.title)}</h2>` : ""}
          <div style="display:flex;justify-content:center;${anim("pop", at)}">${img(s.player.icon, 240)}</div><div class="who">${s.player.name}</div><div class="label">${t[s.kind]}</div>
          <div class="say" data-text data-fit="640">${spoken(s, at + 0.4, "slam", 0.16)}</div></div>`;
        break;
      case "punch":
        body = `<div class="row" style="margin-bottom:60px;${anim("zoom", at, s.seconds, "linear")}">${s.players.map((p) => img(p.icon, 340)).join("")}</div>${title(150)}`;
        break;
      case "vote": {
        body = `${title(110)}<div class="row" style="align-items:flex-start;margin-top:40px">${s.sides.map((side, k) => `<div style="flex:1">
          <div style="display:flex;justify-content:center;${anim("pop", at + 0.3)}">${img(side.target.icon, 230)}</div><div class="who" style="margin:0 0 20px;white-space:nowrap;${s.sides.length > 1 ? "font-size:68px" : ""}">${side.target.name}${film.lang === "fr" ? " " : ""}: ${side.total}</div>
          ${side.voters.map((v, i) => `<div style="display:flex;align-items:center;justify-content:center;gap:24px;font-size:${s.sides.length > 1 ? 44 : 62}px;margin-top:18px;${anim("slam", at + 0.7 + i * 0.45 + k * 0.2, 0.22)}">${img(v.icon, 84)}<span>${v.full}</span></div>`).join("")}</div>`).join("")}</div>
          ${s.after ? `<h1 data-text style="margin-top:50px;color:#ffd23f;${anim("slam", at + s.seconds - 1.9, 0.3)}">${s.after}</h1>` : ""}`;
        break;
      }
      case "out":
        body = `<div style="position:relative;${anim("shake", at + 0.2, 0.5)}">${img(s.player.icon, 380, "filter:grayscale(1) brightness(.6);")}<div style="position:absolute;inset:0;display:grid;place-items:center;font-size:420px;line-height:1;color:#ff1e32;${anim("slam", at + 0.15, 0.25)}">×</div></div><div style="height:50px"></div>${title(150)}${sub(1.1)}`;
        break;
      case "end":
        color = VIOLET;
        body = `${title(140)}<h2 data-text style="background:#9146ff;color:#fff;padding:18px 40px;${anim("pop", at + 0.6)}">${rich(s.sub)}</h2><h2 data-text>AI ARENA</h2>`;
    }
    return `<div class="scene" data-at="${at}" data-to="${at + s.seconds}">${glow(color)}<div class="safe">${body}</div></div>`;
  }).join("") + `<div class="foot">${foot(film)}</div>`;
}
