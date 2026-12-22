// "Messagerie": the game as a phone's group chat that scrolls; secret thoughts slip into it.
import { T, anim, foot, img, rich, spoken } from "../film.js";
const COLORS = ["#ff9f6b", "#7fd0ff", "#ffd45e", "#7c9bff", "#ff8fc4", "#8fe08f", "#6fe0c8", "#d6a0ff"];
export const css = `
  .chat { background:#0c1219; color:#fff; font-family:Inter; }
  .chat .head { position:absolute; left:0; right:0; top:0; height:270px; padding:140px 60px 0; background:#1a242f; display:flex; gap:26px; align-items:center; z-index:10; }
  .chat .head b { font-size:46px; display:block; } .chat .head span { font-size:32px; color:#6fdc8c; }
  .chat .window { position:absolute; left:0; right:0; top:270px; height:1210px; overflow:hidden; }
  .chat .feed { position:absolute; left:44px; right:110px; top:0; }
  .chat .msg { display:flex; gap:22px; align-items:flex-end; margin-bottom:40px; }
  .chat .face { width:120px; height:120px; border-radius:60px; background:#26323f; display:grid; place-items:center; flex:none; }
  .chat .bubble { background:#22303d; border-radius:42px 42px 42px 10px; padding:28px 38px 34px; flex:1; }
  .chat .name { font-size:38px; font-weight:800; margin-bottom:10px; display:flex; justify-content:space-between; }
  .chat .name small { font-weight:600; font-size:28px; color:#9fb0c0; align-self:center; }
  .chat .say { font-size:58px; line-height:1.3; font-weight:600; } .chat em { font-style:normal; color:#ffd45e; font-weight:800; }
  .chat .thought .bubble { background:#2c2150; border:5px dashed #9d80ff; } .chat .thought em { color:#c9b6ff; }
  .chat .wolves .bubble { background:#4a1620; }
  .chat .info { margin:0 auto 40px; background:#1c2733; color:#dfe7ee; border-radius:34px; padding:26px 40px; font-size:46px; line-height:1.35; font-weight:700; text-align:center; }
  .chat .info.big { background:none; font-size:88px; line-height:1.15; font-weight:900; padding:30px 0; }
  .chat .line { display:flex; align-items:center; gap:24px; margin-top:20px; font-size:42px; text-align:left; }
  .chat .cover { position:absolute; inset:0; background:rgba(6,9,14,.93); z-index:20; font-weight:900; }
  .chat .cover h1 { font-size:124px; line-height:1.1; font-weight:900; letter-spacing:-3px; } .chat .cover h2 { font-size:58px; margin-top:50px; font-weight:700; color:#c7d2dc; }
`;
export function html(film) {
  const t = T[film.lang];
  const covers = [];
  const feed = film.scenes.map((s) => {
    const at = s.at, info = (inside, big, from = at) => `<div class="info ${big ? "big" : ""}" data-step="${from}" style="${anim("pop", from, 0.3)}">${inside}</div>`;
    const heading = s.title ? info(rich(s.title), false) : "";
    switch (s.type) {
      case "hook":
      case "end":
        covers.push(`<div class="scene cover" data-at="${at}" data-to="${at + s.seconds}"><div class="safe">${s.players ? `<div style="display:flex;gap:50px;margin-bottom:60px">${s.players.map((p) => `<div class="face" style="width:280px;height:280px;border-radius:140px">${img(p.icon, 190)}</div>`).join("")}</div>` : ""}
          <h1 data-text data-fit="700">${rich(s.title)}</h1><h2 data-text style="${anim("up", at + 0.7)}">${s.type === "end" ? `<span style="background:#9146ff;color:#fff;border-radius:20px;padding:14px 34px">${rich(s.sub)}</span><br><br>AI Arena` : rich(s.sub)}</h2></div></div>`);
        return "";
      case "cast":
        return info(`${rich(s.title)}${s.players.map((p, i) => `<div class="line" style="${anim("up", at + 0.6 + i * 0.7)}"><div class="face">${img(p.icon, 84)}</div><div><b style="font-size:50px">${p.name} : <span style="color:${p.evil ? "#ff6673" : "#6fdc8c"}">${p.role}</span></b><br>${p.note}</div></div>`).join("")}`);
      case "attack":
        return info(`<div style="display:flex;justify-content:center;gap:34px;align-items:center;margin-bottom:22px">${img(s.wolf.icon, 130)}<span style="color:#ff6673;font-size:80px">→</span>${img(s.target.icon, 130)}</div>${rich(s.title)}`)
          + info(`<div style="display:flex;justify-content:center;gap:20px;margin-bottom:16px">${img(s.doctor.icon, 110)}${img(s.doctor.roleIcon, 110)}</div>${rich(s.sub)}`, false, at + 1.8);
      case "quote":
        return heading + `<div class="msg ${s.kind}" data-step="${at}" style="${anim("up", at, 0.3)}"><div class="face">${img(s.player.icon, 84)}</div><div class="bubble">
          <div class="name"><span style="color:${COLORS[s.player.seat % COLORS.length]}">${s.player.name}</span><small>${t[s.kind]}</small></div><div class="say">${spoken(s, at + 0.35)}</div></div></div>`;
      case "punch":
        return info(`<div style="display:flex;justify-content:center;gap:30px;margin-bottom:26px">${s.players.map((p) => img(p.icon, 200)).join("")}</div>${rich(s.title)}`, true);
      case "vote":
        return info(`${rich(s.title)}${s.sides.map((side, k) => `<div class="line" style="font-size:52px;font-weight:900;${anim("in", at + 0.2)}">${img(side.target.icon, 100)}${side.target.name}<span style="margin-left:auto">${side.total} ${t.votes}</span></div>
          ${side.voters.map((v, i) => `<div class="line" style="padding-left:60px;${anim("up", at + 0.6 + i * 0.45 + k * 0.2, 0.25)}">${img(v.icon, 64)}<span>${v.full}</span>${img("icon-vote.png", 64, "margin-left:auto;")}</div>`).join("")}`).join("")}`)
          + (s.after ? info(s.after, true, at + s.seconds - 1.9) : "");
      case "out":
        return info(`<div style="display:flex;justify-content:center;gap:30px;margin-bottom:26px">${img(s.player.icon, 170, "filter:grayscale(1);")}${img("icon-death.png", 170)}</div>${rich(s.title)}`, true) + info(rich(s.sub), false, at + 1.1);
    }
  }).join("");
  return `<div class="head"><div class="face">${img("role-werewolf.png", 84)}</div><div><b>${t.group}</b><span>${t.players}</span></div></div>
    <div class="window"><div class="feed">${feed}</div></div>${covers.join("")}<div class="foot" style="z-index:30">${foot(film)}</div>`;
}
/** The feed scrolls so that the newest message sits at the bottom of the window. */
export function ready(film, root) {
  const feed = root.querySelector(".feed");
  const steps = [...feed.querySelectorAll("[data-step]")].map((e) => ({ at: +e.dataset.step, end: e.offsetTop + e.offsetHeight })).sort((a, b) => a.at - b.at || a.end - b.end);
  const height = 1190;
  return (t) => {
    let y = 40;
    for (const s of steps) {
      if (t < s.at) break;
      const k = Math.min(1, (t - s.at) / 0.3);
      y += (Math.min(40, height - s.end) - y) * (1 - (1 - k) ** 3);
    }
    feed.style.transform = `translateY(${y}px)`;
  };
}
