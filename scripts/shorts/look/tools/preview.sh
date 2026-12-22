#!/usr/bin/env bash
# A quick look at a short before the real drawing: bash tools/preview.sh <match> <folder> [one frame in N, 14]
# <folder>/frames.jpg (contact sheet) and <folder>/preview.mp4 (sound and subtitles right, picture jerky and rough).
# Needs Blender as a Python module: uv venv --python 3.13 bl && uv pip install --python bl/bin/python bpy
set -euo pipefail
export STORY=$1; OUT=$(mkdir -p "$2" && cd "$2" && pwd); N=${3:-14}; cd "$(dirname "$0")/.."
export OUT_DIR=$OUT/drawn; mkdir -p "$OUT_DIR" "$OUT/held"
for p in 0 1 2 3; do PCT=${PCT:-24} SPP=${SPP:-8} bl/bin/python anim.py $p 4 "$N" > "$OUT/log$p.txt" 2>&1 & done; wait
grep -hE "Error|, in " "$OUT"/log?.txt || true
ffmpeg -y -loglevel error -pattern_type glob -i "$OUT_DIR/f*.jpg" -vf "scale=170:-1,tile=13x4:padding=2" -frames:v 1 "$OUT/frames.jpg"
python3 - "$OUT" <<'P'
import sys,glob,shutil;sys.path.insert(0,'.');import plan
o=sys.argv[1];h=sorted(int(f[-9:-4]) for f in glob.glob(o+'/drawn/f*.jpg'))
for i in range(len(plan.frames)):shutil.copy(f'{o}/drawn/f{max([x for x in h if x<=i] or [h[0]]):05d}.jpg',f'{o}/held/f{i:05d}.jpg')
P
python3 compose.py "$OUT/held" "$OUT/preview.mp4"
