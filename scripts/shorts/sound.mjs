// The sound of a film, computed here from sine waves and noise: no recording, no licence.
const RATE = 44100;
const FLAVOURS = {
  trailer: { word: null, drone: 0.16, hit: "boom" },
  chat: { word: null, message: "pop", drone: 0.05, hit: "ding" },
  retro: { word: "blip", drone: 0.0, bass: true, hit: "jingle" },
  casefile: { word: "key", drone: 0.09, hit: "thud" },
};

export function soundtrack(film, style) {
  const flavour = FLAVOURS[style];
  const out = new Float32Array(Math.ceil(film.seconds * RATE));
  let seed = 7;
  const noise = () => ((seed = (seed * 16807) % 2147483647) / 1073741823.5) - 1;
  const add = (at, seconds, wave) => {
    const from = Math.floor(at * RATE);
    for (let i = 0, n = seconds * RATE; i < n && from + i < out.length; i++) if (from + i >= 0) out[from + i] += wave(i / RATE);
  };
  const tone = (at, f, seconds, gain, square) => add(at, seconds, (t) => {
    const s = Math.sin(2 * Math.PI * f * t);
    return (square ? Math.sign(s) * 0.5 : s) * gain * Math.min(1, t * 400) * Math.exp((-4 * t) / seconds);
  });
  const play = {
    boom: (at, g = 0.7) => { add(at, 1.4, (t) => Math.sin(2 * Math.PI * (38 * t + 9 * (1 - Math.exp(-14 * t)))) * g * Math.exp(-3.2 * t)); add(at, 0.12, (t) => noise() * 0.25 * g * Math.exp(-40 * t)); },
    thud: (at, g = 0.7) => { add(at, 0.3, (t) => Math.sin(2 * Math.PI * (70 * t + 3 * (1 - Math.exp(-40 * t)))) * g * Math.exp(-16 * t)); add(at, 0.05, (t) => noise() * 0.4 * g * Math.exp(-70 * t)); },
    pop: (at, g = 0.35) => add(at, 0.12, (t) => Math.sin(2 * Math.PI * (420 * t + 2600 * t * t)) * g * Math.exp(-28 * t)),
    ding: (at, g = 0.3) => { tone(at, 880, 0.5, g); tone(at + 0.09, 1318.5, 0.6, g); },
    jingle: (at, g = 0.22) => [392, 494, 587, 784].forEach((f, i) => tone(at + i * 0.07, f, 0.22, g, true)),
    blip: (at) => tone(at, 340 + Math.abs(noise()) * 90, 0.05, 0.13, true),
    key: (at) => add(at, 0.035, (t) => noise() * 0.2 * Math.exp(-130 * t)),
    heart: (at) => { for (const d of [0, 0.22, 0.95, 1.17, 1.9, 2.12]) add(at + d, 0.25, (t) => Math.sin(2 * Math.PI * 52 * t) * 0.75 * Math.exp(-15 * t)); },
    rise: (at, seconds) => add(at, seconds, (t) => noise() * 0.07 * (t / seconds) ** 2),
  };
  if (flavour.drone)
    add(0, film.seconds, (t) => flavour.drone * (Math.sin(2 * Math.PI * 55 * t) + 0.6 * Math.sin(2 * Math.PI * 82.6 * t) + 0.35 * Math.sin(2 * Math.PI * 65.4 * t)) * (0.7 + 0.3 * Math.sin(0.8 * t)) * 0.6);
  if (flavour.bass) {
    const line = [110, 110, 130.8, 110, 146.8, 130.8, 98, 98];
    for (let at = 0, i = 0; at < film.seconds; at += 0.25, i++) tone(at, line[(i >> 1) % 8] * (i % 2 ? 2 : 1), 0.2, 0.09, true);
  }
  for (const s of film.scenes) {
    if (s.sound === "heart") play.heart(s.at);
    else if (s.sound === "hit" || s.type === "end") play[flavour.hit](s.at);
    else play[flavour.message ?? (style === "retro" ? "pop" : flavour.hit)](s.at, 0.32);
    if (s.words && flavour.word) s.words.forEach((_, i) => play[flavour.word](s.at + 0.35 + i * s.pace));
    if (s.type === "attack") { play.thud(s.at + 1.1, 0.8); tone(s.at + 2, 659, 0.6, 0.2); tone(s.at + 2.08, 988, 0.7, 0.2); }
    if (s.type === "vote") {
      s.sides.forEach((side, k) => side.voters.forEach((_, i) => play.thud(s.at + 0.65 + i * 0.45 + k * 0.2, 0.55)));
      if (s.after) play[flavour.hit](s.at + s.seconds - 1.9);
      else play.rise(s.at + 1.5, s.seconds - 1.5);
    }
    if (s.type === "out") play.boom(s.at + 0.3, 0.9);
  }
  let peak = 0;
  for (const v of out) peak = Math.max(peak, Math.abs(v));
  const gain = 0.8 / Math.max(peak, 0.4), fade = 0.25 * RATE;
  const wav = Buffer.alloc(44 + out.length * 2);
  wav.write("RIFF", 0); wav.writeUInt32LE(36 + out.length * 2, 4); wav.write("WAVEfmt ", 8); wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(RATE, 24); wav.writeUInt32LE(RATE * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write("data", 36); wav.writeUInt32LE(out.length * 2, 40);
  out.forEach((v, i) => wav.writeInt16LE(Math.round(Math.max(-1, Math.min(1, v * gain * Math.min(1, (out.length - i) / fade))) * 32767), 44 + i * 2));
  return wav;
}
