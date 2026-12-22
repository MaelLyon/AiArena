// "Jeu rétro": the arena's pixel art, big sprites and a role-playing game's dialogue box.
import { T, anim, foot, img, rich, spoken } from "../film.js";
export const css = `
  .retro { background:#10131f; color:#fff; font-family:Pixel; }
  .retro .back { position:absolute; left:-596px; top:0; width:2232px; height:1920px; }
  .retro .shade { position:absolute; inset:0; background:linear-gradient(rgba(10,8,24,.62), rgba(10,8,24,.25) 45%, rgba(10,8,24,.8)); }
  .retro h1 { font-size:132px; line-height:1.08; font-weight:700; text-shadow:0 8px 0 #000, 6px 0 0 #000, -6px 0 0 #000, 0 -6px 0 #000; }
  .retro h2 { font-size:74px; line-height:1.2; font-weight:700; text-shadow:0 6px 0 #000, 4px 0 0 #000, -4px 0 0 #000; margin-top:34px; }
  .retro em { font-style:normal; color:#ffd23f; }
  .retro .box { background:#1b2050; border:10px solid #fff; outline:10px solid #0a0c1c; box-shadow:0 24px 0 rgba(0,0,0,.45); padding:52px 46px 44px; text-align:left; position:absolute; left:60px; right:120px; }
  .retro .tag { position:absolute; left:30px; top:-54px; background:#ffd23f; color:#111; font-weight:700; font-size:62px; padding:2px 26px; border:8px solid #0a0c1c; white-space:nowrap; }
  .retro .kind { font-size:50px; color:#aeb8ff; margin-bottom:18px; }
  .retro .say { font-size:86px; line-height:1.08; }
  .retro .thought { background:#3a1d63; border-style:dashed; } .retro .thought .kind { color:#d7bdff; } .retro .wolves { background:#5a1020; } .retro .wolves .kind { color:#ffb3b3; }
  .retro .floor { width:300px; height:40px; border-radius:50%; background:rgba(0,0,0,.45); margin:-10px auto 0; }
  @keyframes hop { from { transform:translateY(0) } to { transform:translateY(-22px) } }
  @keyframes drop { 0% { opacity:0; transform:translateY(-700px) } 70% { opacity:1; transform:translateY(0) } 85% { transform:translateY(-40px) } 100% { transform:translateY(0) } }
  @keyframes lunge { 0%,100% { transform:none } 50% { transform:translateX(150px) } }
`;
const hop = (at, seconds) => `animation:hop .28s steps(3) ${at}s ${Math.max(2, Math.round(seconds / 0.28 / 2) * 2)} alternate both;`;
export function html(film) {
  const t = T[film.lang];
  return film.scenes.map((s) => {
    const at = s.at;
    const title = (size, extra = "") => `<h1 data-text data-fit="520" style="${size ? `font-size:${size}px;` : ""}${at ? anim("pop", at, 0.25, "steps(5)") : ""}${extra}">${rich(s.title)}</h1>`;
    const sub = (d) => (s.sub ? `<h2 data-text style="${anim("pop", at + d, 0.25, "steps(5)")}">${rich(s.sub)}</h2>` : "");
    const sprite = (p, size, move = "") => `<div><div style="${move}">${img(p.icon, size)}</div><div class="floor" style="width:${size * 0.8}px"></div></div>`;
    let body = "", dark = s.night;
    switch (s.type) {
      case "hook":
      case "punch":
        dark = true;
        body = `<div class="safe"><div style="display:flex;gap:70px;margin-bottom:70px">${s.players.map((p) => sprite(p, s.players.length > 1 ? 320 : 448, hop(at, s.seconds))).join("")}</div>${title(144)}${sub(0.8)}</div>`;
        break;
      case "cast":
        body = `<div class="safe">${title(120)}${s.players.map((p, i) => `<div data-text style="display:flex;gap:40px;align-items:center;width:100%;text-align:left;margin-top:70px;background:#1b2050;border:10px solid #fff;outline:10px solid #0a0c1c;padding:30px;${anim("pop", at + 0.6 + i * 0.7, 0.25, "steps(5)")}">${img(p.icon, 192)}
          <div style="font-size:62px;line-height:1.05"><b style="font-size:86px">${p.name}</b><br><b style="color:${p.evil ? "#ff6b78" : "#7dff9a"}">${p.role}</b><br>${p.note}</div>${img(p.roleIcon, 128, "margin-left:auto;")}</div>`).join("")}</div>`;
        break;
      case "attack":
        body = `<div class="safe">${title(116)}<div style="display:flex;gap:150px;margin:90px 0 50px">${sprite(s.wolf, 288, anim("lunge", at + 1, 0.4, "steps(6)"))}<div style="position:relative">${sprite(s.target, 288, anim("shake", at + 1.2, 0.4, "steps(6)"))}
          <div style="position:absolute;left:-60px;top:-60px;width:410px;height:410px;border:14px solid #7dff9a;border-radius:50%;${anim("pop", at + 1.05, 0.2, "steps(4)")}"></div></div></div><div style="${anim("drop", at + 1.7, 0.45, "steps(8)")}">${img(s.doctor.icon, 224)}</div>${sub(2.1)}</div>`;
        break;
      case "quote":
        body = `<div style="position:absolute;left:0;right:60px;top:330px;display:grid;place-items:center">${sprite(s.player, 448, hop(at, s.words.length * s.pace + 0.4))}</div>
          ${s.title ? `<h2 data-text style="position:absolute;left:60px;right:120px;top:190px;margin:0;text-align:center;${anim("in", at)}">${rich(s.title)}</h2>` : ""}
          <div class="box ${s.kind}" data-text style="top:890px;min-height:440px;${anim("pop", at, 0.2, "steps(4)")}"><div class="tag">${s.player.name}</div><div class="kind">${t[s.kind]}</div><div class="say" data-fit="400">${spoken(s, at + 0.35, "in", 0.03)}</div></div>`;
        break;
      case "vote":
        body = `<div class="safe" style="justify-content:flex-start">${title(116)}<div style="display:flex;gap:40px;width:100%;margin-top:40px">${s.sides.map((side, k) => `<div style="flex:1;display:flex;flex-direction:column;align-items:center">${sprite(side.target, s.sides.length > 1 ? 224 : 176, anim("shake", at + 0.7, 2, "steps(12)"))}<b style="font-size:64px;text-shadow:0 6px 0 #000">${side.total} ${t.votes}</b>
          ${side.voters.map((v, i) => `<div style="display:flex;align-items:center;gap:20px;margin-top:18px;line-height:1;font-size:${s.sides.length > 1 ? 50 : 72}px;font-weight:700;background:#0a0c1ccc;padding:10px 24px;${anim("pop", at + 0.6 + i * 0.45 + k * 0.2, 0.2, "steps(4)")}">${img(v.icon, 80)}<span>${v.full}</span>${s.sides.length > 1 ? "" : img("icon-vote.png", 72)}</div>`).join("")}</div>`).join("")}</div>
          ${s.after ? `<h1 data-text style="margin-top:36px;color:#ffd23f;${anim("pop", at + s.seconds - 1.9, 0.25, "steps(5)")}">${s.after}</h1>` : ""}</div>`;
        break;
      case "out":
        dark = true;
        body = `<div class="safe"><div style="display:flex;align-items:flex-end;gap:30px;margin-bottom:60px">${img(s.player.icon, 288, "filter:grayscale(1) brightness(.7);")}<div style="${anim("drop", at + 0.1, 0.5, "steps(9)")}">${img("icon-death.png", 384)}</div></div>${title(150)}${sub(1.1)}</div>`;
        break;
      case "end":
        dark = true;
        body = `<div class="safe">${img("role-werewolf.png", 384)}<div style="height:50px"></div>${title(136)}<h2 data-text style="background:#9146ff;padding:20px 36px;border:8px solid #fff;text-shadow:none;margin-top:60px;${anim("pop", at + 0.6, 0.25, "steps(5)")}">${rich(s.sub)}</h2><h2 data-text>AI ARENA</h2></div>`;
    }
    return `<div class="scene" data-at="${at}" data-to="${at + s.seconds}"><img class="back" src="/web/public/pixel/table-${dark ? "night" : "day"}.png"><div class="shade"${dark ? ' style="background:rgba(8,8,22,.62)"' : ""}></div>${body}</div>`;
  }).join("") + `<div class="foot">${foot(film)}</div>`;
}
