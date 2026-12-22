// The play in pixel art: everything drawn on a 270x480 screen, shown four times bigger.
const W = 270, H = 480;
export function open(canvas, play, pictures) {
  canvas.width = W; canvas.height = H;
  const g = canvas.getContext("2d"); g.imageSmoothingEnabled = false;
  const px = (color, x, y, w, h) => { g.fillStyle = color; g.fillRect(Math.round(x), Math.round(y), Math.round(w), Math.round(h)); };
  const smooth = (x) => { const v = Math.min(1, Math.max(0, x)); return v * v * (3 - 2 * v); };
  // Movements go step by step, like an old game's.
  const step = (x, n) => Math.floor(x * n) / n;
  const COLORS = { "ai-openai.png": ["#1f9d84", "#136a59"], "ai-anthropic.png": ["#d9713f", "#99461f"], "ai-deepseek.png": ["#3e66e0", "#24409c"], "ai-mistral.png": ["#e09a2a", "#9a6413"], "ai-gemini.png": ["#7a66dc", "#4c3d9c"] };
  const tint = (image, color) => { const c = document.createElement("canvas"); c.width = image.width; c.height = image.height; const d = c.getContext("2d"); d.drawImage(image, 0, 0); d.globalCompositeOperation = "source-in"; d.fillStyle = color; d.fillRect(0, 0, c.width, c.height); return c; };
  const wolf = tint(pictures["role-werewolf.png"], "#0a0612");
  const of = (seat) => play.cast.find((x) => x.seat === seat);

  function theatre(night, shift, behind) {
    px(night ? "#0d0a1c" : "#2a2350", 0, 0, W, H);
    for (let i = -1; i < 10; i++) px(night ? "#110d24" : "#322a5e", i * 36 - (shift * 0.3) % 36, 0, 18, 300);
    behind?.();
    for (let y = 0; y < 180; y += 12) { const d = y / 12; px(d % 2 ? (night ? "#23130f" : "#6d4128") : night ? "#28170f" : "#7a4a2d", 0, 300 + y, W, 12); for (let i = -1; i < 5; i++) px(night ? "#1a0d0a" : "#523020", i * 80 + ((d * 37) % 80) - (shift % 80), 300 + y, 2, 12); }
  }
  function curtains(night) {
    const fold = night ? ["#3d0a16", "#2a0610"] : ["#b01c30", "#7d1022"];
    for (const side of [0, 1]) for (let i = 0; i < 4; i++) { const x = side ? W - 7 * (i + 1) : 7 * i; px(fold[i % 2], x, 0, 7, 330 - i * 6); }
    for (let i = 0; i < 18; i++) px(fold[i % 2], i * 15, 0, 15, 34 + Math.round(Math.sin(i * 0.7) ** 2 * 14));
    px("#e6b84a", 0, 30, W, 3);
  }
  function light(x, y, width) {
    g.save(); g.globalCompositeOperation = "lighter";
    for (const [w, a] of [[1, 0.1], [0.72, 0.1]]) { g.fillStyle = `rgba(255,232,170,${a})`; g.beginPath(); g.moveTo(x - 8, 0); g.lineTo(x + 8, 0); g.lineTo(x + (width * w) / 2, y); g.lineTo(x - (width * w) / 2, y); g.fill(); g.beginPath(); g.ellipse(x, y, (width * w) / 2, 13 * w, 0, 0, 7); g.fill(); }
    g.restore();
  }
  /** A player: its cloak, its screen with a face, its mark on the chest. s: size of a drawn pixel. */
  function actor(who, x, y, s, { mood = "calm", loud = 0, t = 0, wave = 0, point = 0, tilt = 0 } = {}) {
    const [main, dark] = COLORS[who.icon] ?? ["#777788", "#444455"];
    g.save(); g.translate(Math.round(x), Math.round(y)); g.rotate(tilt);
    const r = (color, a, b, w, h) => px(color, a * s, b * s, w * s, h * s);
    r("rgba(0,0,0,.45)", -13, -1, 26, 3);
    for (const [w, top, h] of [[14, -34, 6], [18, -28, 8], [22, -20, 10], [26, -10, 10]]) { r(dark, -w / 2 - 1, top, w + 2, h); r(main, -w / 2, top, w - 3, h); }
    const lift = wave * 8;
    r(dark, -16, -28 - lift, 5, 14); r(main, -15, -28 - lift, 3, 13); r("#e8eaf4", -16, -31 - lift + (wave ? 0 : 17), 5, 4);
    if (point) { r(main, 9, -27, 16 * point, 5); r("#e8eaf4", 9 + 16 * point, -28, 5, 6); } else { r(dark, 11, -28 - lift * 0.6, 5, 14); r(main, 12, -28 - lift * 0.6, 3, 13); r("#e8eaf4", 11, -14 - lift * 0.6, 5, 4); }
    g.drawImage(pictures[who.icon], Math.round(-8 * s), Math.round(-28 * s), Math.round(16 * s), Math.round(16 * s));
    const up = -57 - Math.round(loud * 3);
    r("#14151f", -15, up - 1, 30, 25); r("#d9dbe8", -14, up, 28, 23); r("#a4a8bd", -14, up + 20, 28, 3); r("#0a0e1a", -11, up + 3, 22, 16);
    r("#8b8fa6", -1, up - 6, 2, 5); r(main, -2, up - 9, 4, 4);
    const ink = mood === "evil" ? "#ff3348" : mood === "dead" ? "#6a7086" : "#8df5ff", blink = mood === "calm" && (t * 0.37 + who.seat * 0.31) % 1 < 0.04;
    for (const e of [-7, 3]) {
      if (mood === "dead") { for (const [a, b] of [[0, 0], [3, 0], [1, 1], [2, 1], [1, 2], [2, 2], [0, 3], [3, 3]]) r(ink, e + a, up + 5 + b, 1, 1); }
      else if (blink) r(ink, e, up + 8, 4, 1);
      else if (mood === "evil") { const l = e < 0; for (let i = 0; i < 4; i++) r(ink, e + i, up + 5 + (l ? i : 3 - i), 1, 5 - (l ? i : 3 - i)); }
      else if (mood === "shock") { r(ink, e - 1, up + 4, 5, 6); r("#0a0e1a", e + 1, up + 6, 1, 2); }
      else r(ink, e, up + 5, 4, 4);
    }
    const o = Math.round(loud * 5);
    if (mood === "evil") { r(ink, -6, up + 12, 12, 2 + o); for (let i = 0; i < 6; i += 2) r("#0a0e1a", -5 + i * 2, up + 12, 1, 1); }
    else if (mood === "shock" && !loud) r(ink, -2, up + 12, 4, 5);
    else r(ink, -3, up + 13 - Math.floor(o / 2), 6, 1 + o);
    g.restore();
  }

  return {
    draw({ t, beat, local, k, loud }) {
      const victim = of(play.victim), liar = of(play.liar), who = beat.seat != null ? of(beat.seat) : victim;
      const beatAgo = play.beats.indexOf(beat), night = !!beat.dark || beat.type === "end";
      g.setTransform(1, 0, 0, 1, 0, 0);
      let quake = 0;
      if (beat.type === "votes") quake = 5 * Math.exp(-9 * (local % ((0.72 * beat.seconds) / beat.voters.length)));
      if (beat.type === "fall" && local > 0.5) quake = 9 * Math.exp(-7 * (local - 0.5));
      g.translate(Math.round(Math.sin(t * 80) * quake), Math.round(Math.cos(t * 63) * quake));
      if (beat.type === "end") { px("#000", 0, 0, W, H); return; }
      const cx = 122, floor = 352;
      const pan = beat.type === "reveal" ? (1 - smooth(local / 0.35)) * 270 : 0;
      const rise = !beat.wolf ? 0 : beat.dark ? 1 : step(smooth((k - 0.12) / 0.45), 14);
      // The wolf's shadow rises on the curtain behind the liar; its eyes open once it stands.
      theatre(night, beatAgo * 50 + pan, () => {
        if (!rise) return;
        const size = 256, top = 300 - rise * 262;
        if (night) px("#3a1030", 0, 0, W, 300);
        g.globalAlpha = 0.95; g.drawImage(wolf, cx - size / 2, top, size, size); g.globalAlpha = 1;
        if (beat.dark || k > 0.5) for (const side of [-1, 1]) for (let i = 0; i < 6; i++) px("#ff2438", cx + side * (20 + i * 5) - 3, top + 96 - i * 4, 6, 6 + i);
      });
      const crowd = (except) => play.cast.filter((p) => p !== except && !(p === victim && beat.dark)).forEach((p, i, all) => actor(p, 42 + (i * 160) / Math.max(1, all.length - 1), 312, 1, { t }));
      if (beat.type === "line") {
        const evil = beat.wolf && (beat.dark || k > 0.5);
        if (!beat.dark) crowd(who);
        light(cx, floor + 4, beat.dark ? 90 : 150);
        actor(who, cx, floor, beat.wolf ? 2.6 + step(k, 6) * 0.2 : 3.1 + step(k, 6) * 0.35, { mood: evil ? "evil" : beat.thought ? "calm" : "calm", loud: step(loud, 5), t, wave: beat.thought ? 0 : step(Math.max(0, Math.sin(t * 6)) * 0.6 + loud * 0.4, 4) });
        if (beat.thought) for (const [a, b, s] of [[52, 232, 5], [64, 214, 8], [80, 190, 13]]) px("#d9c6ff", cx + a, b - Math.round(Math.sin(t * 3) * 2), s, s);
      } else if (beat.type === "reveal") {
        light(cx, floor + 4, 150);
        actor(liar, cx - 270 + pan, floor, 3.3, { mood: "evil", t });
        actor(who, cx + pan, floor, 3.2, { mood: "shock", t });
        if (local > 0.5) { const fall = step(Math.min(1, (local - 0.5) / 0.22), 6); g.drawImage(pictures[victim.roleIcon], cx - 32, -64 + fall * 168 - (local > 0.72 && local < 0.84 ? 8 : 0), 64, 64); }
      } else if (beat.type === "votes") {
        const n = Math.floor((k / 0.72) * beat.voters.length);
        if (k < 0.72) {
          const v = of(beat.voters[n]), inside = (local % ((0.72 * beat.seconds) / beat.voters.length)) * 12;
          px(["#8f1626", "#16357f", "#8f1626", "#16357f"][n % 4], 0, 0, W, H);
          for (let i = 0; i < 14; i++) px("rgba(255,255,255,.16)", ((i * 71 + t * 900) % 330) - 60, 30 + i * 32, 60, 3);
          actor(v, 92, 372, 4, { t, point: step(Math.min(1, inside), 3) });
        } else { light(cx, floor + 4, 150); actor(victim, cx, floor, 3.2, { mood: "shock", t }); }
      } else if (beat.type === "fall") {
        light(cx, floor + 4, 150);
        const f = step(smooth(local / 0.5) ** 2, 8);
        actor(victim, cx + f * 70, floor - f * 14, 3.2, { mood: local > 0.45 ? "dead" : "shock", t, tilt: -f * 1.5 });
      }
      curtains(night);
      if (beat.type === "fall") { const d = step(smooth((local - 1.2) / 0.4), 5); px(`rgba(0,0,0,${d})`, -20, -20, W + 40, H + 40); }
    },
  };
}
