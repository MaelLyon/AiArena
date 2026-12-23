#!/usr/bin/env python3
"""The stream's music and sound effects, computed here note by note: no recording, no sample,
so no licence and no claim on Twitch. Writes web/public/sound/*.ogg (Opus).

    pip install numpy ; python3 scripts/stream-sound/make.py [name ...]      (needs ffmpeg)

Same seed, same music: change SEED or a piece below to compose another one."""
import subprocess, sys
from pathlib import Path
import numpy as np

SR = 48000
SEED = 22
OUT = Path(__file__).resolve().parents[2] / "web/public/sound"
rng = np.random.default_rng(SEED)


# ---- instruments: each returns a mono note ----

def times(seconds): return np.arange(int(seconds * SR)) / SR
def hz(midi): return 440 * 2 ** ((midi - 69) / 12)

def smooth(x, width):
    """Moving average: a cheap low-pass."""
    c = np.cumsum(np.concatenate([np.zeros(width), x]))
    return (c[width:] - c[:-width]) / width

def pluck(midi, seconds=2.5, bright=0.5):
    """A gut string (Karplus-Strong), computed one period at a time."""
    period = SR / hz(midi)
    p = int(period)
    burst = rng.uniform(-1, 1, p + 1)
    for _ in range(int(1 + 5 * (1 - bright))):
        burst = 0.5 * (burst + np.roll(burst, 1))
    n = int(seconds * SR)
    y = np.zeros(n + 2 * p + 2)
    y[1:p + 2] = burst
    loss = 0.5 * 0.001 ** (1 / (hz(midi) * seconds * 1.4))
    at = p + 2
    while at < len(y):
        size = min(p, len(y) - at)
        y[at:at + size] = loss * (y[at - p:at - p + size] + y[at - p - 1:at - p - 1 + size])
        at += size
    # The loop is p + 0.5 samples long: read slightly faster or slower to be in tune.
    pos = np.arange(n) * (p + 0.5) / period
    y = np.interp(pos, np.arange(len(y)), y)
    y -= y.mean()
    y[-2400:] *= np.linspace(1, 0, 2400)
    return y / (np.abs(y).max() + 1e-9)

def pad(midi, seconds, attack=1.5, bright=4):
    """Low strings: three detuned voices, few harmonics."""
    t = times(seconds); y = np.zeros_like(t)
    for cents in (-6, 0, 7):
        f = hz(midi + cents / 100)
        drift = 0.9 * np.sin(2 * np.pi * rng.uniform(0.1, 0.25) * t + rng.uniform(0, 6))
        for k in range(1, 9):
            y += np.sin(2 * np.pi * f * k * t + drift + rng.uniform(0, 6)) * np.exp(-k / bright) / k
    a = min(attack, seconds / 2)
    return y / 3 * np.clip(t / a, 0, 1) * np.clip((seconds - t) / a, 0, 1)

def flute(midi, seconds, gain=1.0):
    t = times(seconds)
    vibrato = 0.1 * np.clip((t - 0.25) * 2, 0, 1) * np.sin(2 * np.pi * 4.8 * t)
    phase = 2 * np.pi * np.cumsum(hz(midi + vibrato)) / SR
    y = np.sin(phase) + 0.28 * np.sin(2 * phase) + 0.09 * np.sin(3 * phase)
    breath = smooth(rng.uniform(-1, 1, len(t)), 6) * 0.10
    env = np.clip(t / 0.07, 0, 1) * np.clip((seconds - t) / 0.12, 0, 1) * (0.85 + 0.15 * np.sin(np.pi * t / seconds))
    return (y + breath) * env * gain * 0.6

def bell(midi, seconds, partials=((0.5, .5, 1), (1, 1, .8), (1.19, .5, .6), (1.5, .3, .5), (2, .6, .4), (2.74, .25, .25), (3.76, .15, .15))):
    """partials: ratio, gain, share of the length."""
    t = times(seconds); y = np.zeros_like(t)
    for ratio, gain, length in partials:
        y += gain * np.sin(2 * np.pi * hz(midi) * ratio * t + rng.uniform(0, 6)) * np.exp(-6 * t / (seconds * length))
    return y * np.clip(t / 0.004, 0, 1) * np.clip((seconds - t) / 0.1, 0, 1) / 2.5

def drum(low=62, seconds=0.9, skin=0.25):
    t = times(seconds)
    y = np.sin(2 * np.pi * (low * t + low / 18 * (1 - np.exp(-22 * t)))) * np.exp(-6.5 * t)
    return (y + skin * smooth(rng.uniform(-1, 1, len(t)), 8) * np.exp(-45 * t)) * np.clip(t / 0.002, 0, 1)

def howl(top=69, seconds=3.2):
    t = times(seconds); x = t / seconds
    curve = np.interp(x, [0, .14, .3, .62, .8, 1], [-9, -2, 0, 0.3, -1.5, -8])
    vibrato = 0.18 * np.sin(2 * np.pi * 5.3 * t) * np.clip((x - .25) * 4, 0, 1)
    phase = 2 * np.pi * np.cumsum(hz(top + curve + vibrato)) / SR
    y = sum(g * np.sin(k * phase) for k, g in ((1, 1), (2, .42), (3, .16), (4, .07)))
    y += 0.05 * smooth(rng.uniform(-1, 1, len(t)), 10)
    return y * np.interp(x, [0, .1, .3, .7, 1], [0, .6, 1, .8, 0]) * 0.5


# ---- mixing ----

class Mix:
    def __init__(self, seconds):
        self.dry = np.zeros((int(seconds * SR), 2)); self.wet = np.zeros_like(self.dry)
    def add(self, at, y, gain=1.0, pan=0.0, room=0.35):
        i = max(0, int(at * SR)); n = min(len(y), len(self.dry) - i)
        if n <= 0: return
        a = (pan + 1) * np.pi / 4
        s = y[:n, None] * gain * np.array([np.cos(a), np.sin(a)])
        self.dry[i:i + n] += s * (1 - room); self.wet[i:i + n] += s * room
    def render(self, tail=2.8, fade_in=0.0, fade_out=0.05):
        n = int(tail * SR); t = np.arange(n) / SR
        size = 1 << int(np.ceil(np.log2(len(self.wet) + n)))
        out = self.dry.copy()
        for c in (0, 1):
            ir = smooth(rng.normal(0, 1, n), 5) * np.exp(-6.9 * t / tail) * np.clip(t / 0.012, 0, 1)
            ir /= np.sqrt((ir ** 2).sum())
            out[:, c] += 0.9 * np.fft.irfft(np.fft.rfft(self.wet[:, c], size) * np.fft.rfft(ir, size), size)[:len(out)]
        x = np.arange(len(out)) / SR; end = x[-1]
        env = np.clip((end - x) / fade_out, 0, 1)
        if fade_in: env = env * np.clip(x / fade_in, 0, 1)
        out *= env[:, None]
        return out / np.abs(out).max() * 0.8


# ---- melodies ----

def scale_notes(root, steps, low, high):
    return [m for m in range(low, high + 1) if (m - root) % 12 in steps]

def phrase(notes, chords, rhythm, start):
    """One phrase: a chord note on each bar's first beat, small steps in between."""
    out, i = [], min(range(len(notes)), key=lambda k: abs(notes[k] - start))
    for bar, chord in enumerate(chords):
        for n, (beat, length) in enumerate(rhythm[bar % len(rhythm)]):
            if n == 0:
                near = [k for k in range(len(notes)) if notes[k] % 12 in chord and abs(k - i) <= 3]
                if near: i = int(rng.choice(near))
            else:
                i += int(rng.choice([-1, 1, 1, -1, -2, 2], p=[.3, .3, .12, .12, .08, .08]))
            i = min(max(i, 0), len(notes) - 1)
            out.append((bar, beat, length, notes[i]))
    return out

def triad(root, minor): return [root, root + (3 if minor else 4), root + 7]


# ---- the three pieces, about three minutes each ----

def night():
    """Dark and sparse: low strings, a harp far away, a lonely flute."""
    beat = 60 / 58; bar = 4 * beat
    prog = [(38, 1), (34, 0), (43, 1), (45, 0), (38, 1), (41, 0), (43, 1), (38, 1)]
    bars = 40; m = Mix(bars * bar + 5)
    notes = scale_notes(2, (0, 2, 3, 5, 7, 8, 10), 62, 79)
    pcs = [[x % 12 for x in triad(r, mi)] for r, mi in prog]
    a = phrase(notes, pcs[:4], [[(0, 2), (2, 1), (3, 1)], [(0, 3)], [(0, 1.5), (1.5, .5), (2, 2)], [(0, 3.5)]], 74)
    b = phrase(notes, pcs[4:], [[(1, 1), (2, 2)], [(0, 2), (2, 2)], [(0, 1), (1, 1), (2, 2)], [(0, 3.5)]], 69)
    for i in range(bars):
        r, mi = prog[i % 8]; at = i * bar; c = triad(r, mi)
        for k, x in enumerate(c): m.add(at, pad(x + 12, bar + 1.6, 1.6, 2.5), .13, (k - 1) * .5, .5)
        m.add(at, pad(r if r > 36 else r + 12, bar + 1.2, 1.2, 2), .2, 0, .3)
        if i >= 2:
            tones = [c[0] + 24, c[2] + 24, c[1] + 36, c[2] + 36, c[1] + 36, c[2] + 24]
            for k in range(8):
                if rng.random() < (.62 if i % 8 < 6 else .4):
                    m.add(at + k * beat / 2 + rng.normal(0, .012), pluck(tones[k % 6], 3, .35), rng.uniform(.10, .19), .35 * np.sin(k), .5)
        if i % 2 == 0 and i >= 4:
            m.add(at, drum(48, 1.2, .08), .32, 0, .4); m.add(at + .42, drum(46, 1.2, .05), .2, 0, .4)
    for section, tune in ((8, a), (12, b), (20, a), (28, a), (32, b)):
        for b_, beat_, length, n in tune:
            m.add((section + b_) * bar + beat_ * beat, flute(n, length * beat * .97), .17, .15, .6)
    return m.render(3.8, 2, 5)

def day():
    """The village square: a lute in six-eight, a small drum, a flute that dances a little."""
    e = 60 / 104 / 1.5; bar = 6 * e
    first = [(38, 1), (36, 0), (38, 1), (45, 1), (38, 1), (36, 0), (43, 0), (38, 1)]
    second = [(41, 0), (36, 0), (43, 0), (38, 1), (41, 0), (36, 0), (45, 1), (38, 1)]
    form = [first, first, second, first, first, second, second, first, first, second, first, first]
    notes = scale_notes(2, (0, 2, 3, 5, 7, 9, 10), 65, 83)
    rhythm = [[(0, 2), (2, 1), (3, 2), (5, 1)], [(0, 3), (3, 3)], [(0, 1), (1, 1), (2, 1), (3, 3)], [(0, 5)]]
    chords = lambda prog: [[x % 12 for x in triad(r, mi)] for r, mi in prog]
    a, b = phrase(notes, chords(first), rhythm, 74), phrase(notes, chords(second), rhythm, 77)
    m = Mix(len(form) * 8 * bar + 5)
    for s, prog in enumerate(form):
        for i, (r, mi) in enumerate(prog):
            at = (s * 8 + i) * bar; c = triad(r, mi)
            pattern = [c[0] + 12, c[2] + 12, c[1] + 24, c[0] + 24, c[1] + 24, c[2] + 12]
            for k, n in enumerate(pattern):
                m.add(at + k * e + rng.normal(0, .007), pluck(n, 1.8, .6), (.3 if k in (0, 3) else .19) * rng.uniform(.85, 1.1), -.3, .25)
            m.add(at, pluck(r, 2.2, .3), .34, 0, .2)
            if s % 6 != 0:
                for k, g in ((0, .3), (3, .16), (5, .1)): m.add(at + k * e, drum(74, .5, .4), g, .1, .25)
            if s in (2, 5, 6, 9):
                for k, x in enumerate(c): m.add(at, pad(x + 12, bar + .6, .5, 3), .06, (k - 1) * .5, .4)
        tune = {1: a, 2: b, 4: a, 5: b, 7: a, 9: b, 10: a}.get(s)
        for b_, k, length, n in tune or []:
            m.add((s * 8 + b_) * bar + k * e + .01, flute(n, length * e * .92), .15, .3, .4)
        if s in (3, 6):   # the lute alone answers, an octave lower
            for b_, k, length, n in a if s == 3 else b:
                m.add((s * 8 + b_) * bar + k * e, pluck(n, 2, .75), .26, .25, .35)
    return m.render(2.2, .5, 5)

def interlude():
    """Between two matches: a slow harp, warm strings."""
    beat = 60 / 72; bar = 3 * beat
    prog = [(43, 0), (38, 0), (40, 1), (36, 0), (43, 0), (36, 0), (38, 0), (43, 0)]
    bars = 48; m = Mix(bars * bar + 5)
    notes = scale_notes(7, (0, 2, 4, 7, 9), 67, 86)
    tune = phrase(notes, [[x % 12 for x in triad(r, mi)] for r, mi in prog], [[(0, 2), (2, 1)], [(0, 1), (1, 1), (2, 1)], [(0, 2), (2, 1)], [(0, 3)]], 74)
    for i in range(bars):
        r, mi = prog[i % 8]; at = i * bar; c = triad(r, mi)
        for k, n in enumerate([c[0], c[2], c[0] + 12, c[1] + 12, c[2] + 12, c[1] + 12]):
            m.add(at + k * beat / 2 + rng.normal(0, .01), pluck(n + 12, 3, .45), .24 if k == 0 else .16, -.4 + k * .16, .45)
        for k, x in enumerate(c): m.add(at, pad(x + 12, bar + 1.2, 1, 2.5), .08, (k - 1) * .5, .5)
    for section in (8, 16, 32, 40):
        for b_, k, length, n in tune:
            m.add((section + b_) * bar + k * beat, pluck(n, 3.2, .6) if section in (8, 32) else flute(n, length * beat * .95), .26 if section in (8, 32) else .13, .2, .5)
    return m.render(3, 1, 5)


# ---- the effects ----

def fx_night():
    m = Mix(6); m.add(0, bell(33, 5), .5, 0, .5); m.add(0, drum(44, 1.5, .05), .6)
    m.add(.5, howl(69, 3.2), .34, -.4, .75); m.add(1.7, howl(64, 3), .16, .6, .85); return m.render(3, 0, 1)

def fx_day():
    m = Mix(5); m.add(0, bell(62, 4), .55, 0, .45); m.add(1.1, bell(62, 3.6), .42, 0, .45)
    for at, f, pan in ((.5, 3100, -.6), (.68, 3500, -.6), (.86, 3200, -.6), (1.9, 3900, .6), (2.02, 3600, .6), (2.14, 4100, .6)):
        t = times(.11); m.add(at, np.sin(2 * np.pi * (f * t + 2600 * t * t)) * np.sin(np.pi * t / .11) ** 2, .07, pan, .5)
    return m.render(2.5, 0, 1)

def fx_death():
    m = Mix(4.5); m.add(0, drum(50, 1.4, .5), 1, 0, .3); m.add(.38, drum(41, 1.8, .2), .9, 0, .35)
    for n, g in ((38, .3), (44, .2), (50, .16)): m.add(.38, bell(n, 3.8), g, 0, .5)
    return m.render(3, 0, 1)

def fx_wolf():
    t = times(1.7); f = np.interp(t, [0, .4, 1.7], [62, 84, 52])
    phase = 2 * np.pi * np.cumsum(f) / SR
    throat = sum(np.sin(k * phase + k) / k ** .8 for k in range(1, 14)) * (1 + .7 * np.sin(2 * np.pi * 27 * t))
    y = smooth(throat, 24) + .7 * smooth(rng.uniform(-1, 1, len(t)), 14) * (1 + np.sin(2 * np.pi * 27 * t))
    m = Mix(3); m.add(0, y * np.sin(np.pi * t / 1.7) ** .8, .3, 0, .3); return m.render(1.8, 0, .5)

def fx_power():
    m = Mix(3.6)
    glass = ((1, 1, 1), (2.76, .4, .5), (5.4, .15, .3))
    for k, n in enumerate((74, 81, 86, 93)): m.add(k * .11, bell(n, 2.6, glass), .3 - .03 * k, -.5 + k * .33, .6)
    return m.render(2.6, 0, 1)

def fx_protect():
    m = Mix(3.4)
    for k, n in enumerate((62, 66, 69, 74, 78)): m.add(k * .09, pluck(n, 2.6, .6), .35, -.4 + k * .2, .5)
    m.add(.1, pad(62, 2.6, .8, 2), .12, 0, .5); return m.render(2.4, 0, 1)

def fx_vote():
    t = times(.22); y = (np.sin(2 * np.pi * 330 * t) + .6 * np.sin(2 * np.pi * 815 * t)) * np.exp(-38 * t) + .3 * smooth(rng.uniform(-1, 1, len(t)), 4) * np.exp(-90 * t)
    m = Mix(.7); m.add(0, y * np.clip(t / .001, 0, 1), .7, 0, .25); return m.render(.5, 0, .1)

def fx_village():
    m = Mix(6)
    for at, chord in ((0, (50, 57, 62, 66)), (.42, (55, 62, 67, 71)), (.84, (57, 64, 69, 73)), (1.4, (50, 57, 62, 66, 69, 74))):
        for k, n in enumerate(chord): m.add(at + k * .02, pluck(n, 3, .7), .3, -.4 + k * .18, .4)
        m.add(at, drum(66, .8, .3), .4)
    for at, n, l in ((0, 74, .4), (.42, 79, .4), (.84, 76, .5), (1.4, 78, 1.8)): m.add(at, flute(n, l), .22, .2, .5)
    m.add(1.4, bell(62, 4), .35, 0, .5); return m.render(2.8, 0, 1.2)

def fx_wolves():
    m = Mix(7)
    for at in (0, .5): m.add(at, drum(46, 1.6, .2), .8)
    for n in (38, 45, 50, 53): m.add(.5, pad(n, 5, .4, 3), .2, 0, .5)
    m.add(.9, howl(67, 3.4), .32, -.3, .7); m.add(1.9, howl(71, 3.2), .24, .5, .75); m.add(2.7, howl(62, 3), .16, 0, .8)
    return m.render(3.4, 0, 1.5)


PIECES = dict(night=night, day=day, interlude=interlude)
EFFECTS = {"fx-night": fx_night, "fx-day": fx_day, "fx-death": fx_death, "fx-wolf": fx_wolf, "fx-power": fx_power,
           "fx-protect": fx_protect, "fx-vote": fx_vote, "fx-village": fx_village, "fx-wolves": fx_wolves}

def write(name, sound, bitrate, loudness=None):
    OUT.mkdir(parents=True, exist_ok=True)
    pcm = (np.clip(sound, -1, 1) * 32767).astype("<i2").tobytes()
    # The three pieces at the same loudness: the volume does not jump from one to the next.
    level = ["-af", f"loudnorm=I={loudness}:TP=-2:LRA=11", "-ar", str(SR)] if loudness else []
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-f", "s16le", "-ar", str(SR), "-ac", "2", "-i", "-", *level,
                    "-map_metadata", "-1", "-c:a", "libopus", "-b:a", bitrate, str(OUT / f"{name}.ogg")], input=pcm, check=True)
    print(f"{name}: {len(sound) / SR:.0f} s, {(OUT / f'{name}.ogg').stat().st_size // 1024} kB")

if __name__ == "__main__":
    for name in sys.argv[1:] or [*PIECES, *EFFECTS]:
        rng = np.random.default_rng([SEED, *name.encode()])   # each file alone gives the same sound
        if name in PIECES: write(name, PIECES[name](), "64k", -20)
        else: write(name, EFFECTS[name](), "64k")
