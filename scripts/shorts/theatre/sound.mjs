// The sound of a play: the voices, over music and noises computed here (no recording).
import { readFileSync } from "node:fs";
const RATE = 44100;

/** A mono 16-bit wav, samples from -1 to 1. */
export function readWav(file) {
  const b = readFileSync(file);
  let rate = 0;
  for (let at = 12; at < b.length - 8; at += 8 + b.readUInt32LE(at + 4) + (b.readUInt32LE(at + 4) % 2)) {
    const id = b.toString("ascii", at, at + 4), size = b.readUInt32LE(at + 4);
    if (id === "fmt ") { rate = b.readUInt32LE(at + 12); if (b.readUInt16LE(at + 10) !== 1 || b.readUInt16LE(at + 22) !== 16) throw new Error(`${file}: mono 16-bit wav expected.`); }
    if (id === "data") return { rate, samples: Float32Array.from({ length: Math.min(size, b.length - at - 8) >> 1 }, (_, i) => b.readInt16LE(at + 8 + i * 2) / 32768) };
  }
  throw new Error(`${file}: no sound.`);
}

export function playSound(play) {
  const out = new Float32Array(Math.ceil(play.seconds * RATE));
  let seed = 11;
  const noise = () => ((seed = (seed * 16807) % 2147483647) / 1073741823.5) - 1;
  const add = (at, seconds, wave) => { const from = Math.floor(at * RATE); for (let i = 0; i < seconds * RATE && from + i < out.length; i++) out[from + i] += wave(i / RATE); };
  const note = (at, f, seconds, gain) => add(at, seconds, (t) => (Math.sin(2 * Math.PI * f * t) + 0.5 * Math.sin(4 * Math.PI * f * t) + 0.3 * Math.sin(6 * Math.PI * f * t)) * gain * Math.min(1, t * 60) * Math.exp((-3 * t) / seconds));
  const drum = (at, gain) => { add(at, 0.7, (t) => Math.sin(2 * Math.PI * (48 * t + 5 * (1 - Math.exp(-25 * t)))) * gain * Math.exp(-7 * t)); add(at, 0.08, (t) => noise() * 0.3 * gain * Math.exp(-50 * t)); };
  const chord = (at, seconds, gain) => [73.4, 110, 146.8, 174.6, 207.7].forEach((f) => note(at, f, seconds, gain));
  for (const b of play.beats) {
    if (b.type === "line") {
      // A low trembling under the wolf, near silence under a thought.
      const bed = b.wolf ? 0.05 : 0.018;
      add(b.at, b.seconds, (t) => bed * Math.min(1, t * 3, (b.seconds - t) * 5) * (Math.sin(2 * Math.PI * 73.4 * t) + 0.7 * Math.sin(2 * Math.PI * 77.8 * t)) * (0.6 + 0.4 * Math.sin(2 * Math.PI * 7 * t)));
      if (b === play.beats[0]) { drum(0, 0.8); chord(0, 1.2, 0.05); }
      if (b.voice.file) {
        const { samples, rate } = readWav(b.voice.file);
        let peak = 0; for (const v of samples) peak = Math.max(peak, Math.abs(v));
        const g = 0.75 / (peak || 1), read = (t) => { const x = t * rate, i = Math.floor(x); return ((samples[i] ?? 0) * (1 - x + i) + (samples[i + 1] ?? 0) * (x - i)) * g; };
        add(b.at + b.voice.from, b.voice.seconds, read);
        // A thought echoes in the head.
        for (const [d, k] of b.thought ? [[0.09, 0.4], [0.19, 0.28], [0.31, 0.18], [0.45, 0.1]] : [[0.05, 0.1], [0.09, 0.06]]) add(b.at + b.voice.from + d, b.voice.seconds, (t) => read(t) * k);
      }
    } else if (b.type === "reveal") {
      add(b.at, 0.4, (t) => noise() * 0.18 * Math.sin((Math.PI * t) / 0.4));
      drum(b.at + 0.55, 1); chord(b.at + 0.55, 2, 0.11);
    } else if (b.type === "votes") b.voters.forEach((_, i) => { const x = b.at + (i * 0.72 * b.seconds) / b.voters.length; drum(x, 0.9); note(x, 220 * 2 ** (i / 12), 0.25, 0.14); });
    else if (b.type === "fall") { add(b.at, 0.5, (t) => Math.sin(2 * Math.PI * (700 * t - 550 * t * t)) * 0.12); drum(b.at + 0.52, 1.2); }
    else if (b.type === "end") { drum(b.at, 1); chord(b.at, 1.1, 0.1); }
  }
  let peak = 0.5; for (const v of out) peak = Math.max(peak, Math.abs(v));
  const wav = Buffer.alloc(44 + out.length * 2);
  wav.write("RIFF", 0); wav.writeUInt32LE(36 + out.length * 2, 4); wav.write("WAVEfmt ", 8); wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(1, 22);
  wav.writeUInt32LE(RATE, 24); wav.writeUInt32LE(RATE * 2, 28); wav.writeUInt16LE(2, 32); wav.writeUInt16LE(16, 34); wav.write("data", 36); wav.writeUInt32LE(out.length * 2, 40);
  out.forEach((v, i) => wav.writeInt16LE(Math.round((v / peak) * 0.88 * 32767), 44 + i * 2));
  return wav;
}
