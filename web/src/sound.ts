import { useEffect } from "react";
import type { StreamSound } from "./types";

// The stream's music and effects: files of public/sound, composed by scripts/stream-sound/make.py.
// Silent everywhere but on the stream page: a scene may ask for an effect at any time, it is
// heard only once useMusic has given a volume. A browser that refuses to play (a visitor who
// has not clicked yet) stays silent.

export type Music = "night" | "day" | "interlude";
export type Effect = "night" | "day" | "death" | "wolf" | "power" | "protect" | "vote" | "village" | "wolves";

const FadeMs = 2500;
/** Steps of a fade: few, the stream's server has little processor to spare. */
const StepMs = 125;
/** The music under an effect. */
const Ducked = 0.45;
const DuckMs = 2200;

const file = (name: string) => `/sound/${name}.ogg`;
const volume = { music: 0, effects: 0 };
const tracks = new Map<Music, HTMLAudioElement>();
const effects = new Map<Effect, HTMLAudioElement>();
let current: Music | undefined;
let duckedUntil = 0;
let fading: ReturnType<typeof setInterval> | undefined;

/** Brings every track to its volume: the current one up, the others down then paused. */
function fade() {
  if (fading) return;
  fading = setInterval(() => {
    let settled = true;
    const ducked = Date.now() < duckedUntil;
    for (const [name, audio] of tracks) {
      const target = name === current ? volume.music * (ducked ? Ducked : 1) : 0;
      const step = StepMs / FadeMs;
      // Under an effect the music steps back at once; it comes back slowly.
      const next = audio.volume > target ? Math.max(target, audio.volume - step * (ducked ? 5 : 1)) : Math.min(target, audio.volume + step);
      audio.volume = next;
      if (next !== target || ducked) settled = false;
      if (next === 0 && target === 0 && !audio.paused) audio.pause();
    }
    if (settled) {
      clearInterval(fading);
      fading = undefined;
    }
  }, StepMs);
}

function play(name: Music | undefined) {
  current = name;
  if (name && volume.music > 0) {
    let audio = tracks.get(name);
    if (!audio) {
      audio = new Audio(file(name));
      audio.loop = true;
      audio.volume = 0;
      tracks.set(name, audio);
    }
    // Goes on where it stopped: a short night does not always play the same first bars.
    if (audio.paused) audio.play().catch(() => {});
  }
  fade();
}

/** Plays an effect, over a music that steps back. */
export function playEffect(name: Effect) {
  if (volume.effects <= 0) return;
  let audio = effects.get(name);
  if (!audio) effects.set(name, (audio = new Audio(file(`fx-${name}`))));
  audio.volume = volume.effects;
  audio.currentTime = 0;
  audio.play().catch(() => {});
  // A vote is a short knock: the music stays.
  if (name !== "vote") {
    duckedUntil = Date.now() + DuckMs;
    fade();
  }
}

/** The music of a page, and the volumes (0 to 100) of its music and effects. Silent once the page is left. */
export function useMusic(music: Music, sound: StreamSound | undefined) {
  const level = sound?.music ?? 0;
  const effectsLevel = sound?.effects ?? 0;
  useEffect(() => {
    volume.music = level / 100;
    volume.effects = effectsLevel / 100;
    play(music);
  }, [music, level, effectsLevel]);
  useEffect(
    () => () => {
      volume.music = volume.effects = 0;
      play(undefined);
    },
    [],
  );
}
