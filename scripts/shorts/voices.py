"""Speaks the lines of a play with free voices, on this machine (Piper, French).

node theatre.mjs ... --lines > lines.json, then:
python3 voices.py --lines lines.json --model fr_FR-upmc-medium.onnx --match 23 --out voices
Needs piper-tts and ffmpeg. The voice of a role: a man's, lowered, for the wolf; a woman's for the others.
"""
import argparse, json, pathlib, subprocess, wave
from piper import PiperVoice, SynthesisConfig

JESSICA, PIERRE = 0, 1
# Names a French voice would misread.
SOUNDS = {"DeepSeek": "Dipe sic", "GPT": "J P T", "Claude": "Claude", "Gemini": "Djéminaï"}

args = argparse.ArgumentParser()
for name in ("lines", "model", "match", "out"):
    args.add_argument(f"--{name}", required=True)
args = args.parse_args()
voice = PiperVoice.load(args.model)
lines = json.loads(pathlib.Path(args.lines).read_text())
out = pathlib.Path(args.out)
out.mkdir(parents=True, exist_ok=True)
liar = lines[0]["seat"]
for line in lines:
    text = line["text"]
    for name, sound in SOUNDS.items():
        text = text.replace(name, sound)
    wolf = line["seat"] == liar
    # length: slower is above 1; noise: how much the tone varies; pitch: below 1 is deeper.
    speaker, length, noise, pitch = (PIERRE, 1.12, 0.9, 0.84) if line["dark"] else (PIERRE, 1.0, 0.8, 0.93) if wolf else (JESSICA, 1.0, 0.85, 1.06)
    raw = out / "raw.wav"
    with wave.open(str(raw), "wb") as file:
        voice.synthesize_wav(text, file, syn_config=SynthesisConfig(speaker_id=speaker, length_scale=length, noise_scale=noise, noise_w_scale=0.9))
    # A light metal double makes it a machine's voice without losing a word.
    effects = f"asetrate=22050*{pitch},aresample=44100,atempo={1 / max(pitch, 0.9):.3f},silenceremove=start_periods=1:start_threshold=-45dB,aecho=0.9:0.5:12:0.35,acompressor=threshold=-20dB:ratio=3"
    subprocess.run(["ffmpeg", "-y", "-loglevel", "error", "-i", raw, "-af", effects, "-ac", "1", "-ar", "44100", "-c:a", "pcm_s16le", out / f"{args.match}-{line['item']}-fr.wav"], check=True)
    raw.unlink()
