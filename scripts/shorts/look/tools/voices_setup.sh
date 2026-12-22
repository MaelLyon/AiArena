#!/usr/bin/env bash
# What the voices need, in a folder outside the repository: bash voices_setup.sh <folder>. About 15 GB, a few minutes.
# Hosts to allow: huggingface.co and us.aws.cdn.hf.co.
set -euo pipefail
mkdir -p "$1"; cd "$1"
[ -d venv ] || uv venv -q --python 3.12 venv
uv pip install -q --python venv/bin/python qwen-tts soundfile faster-whisper
export HF_HUB_DISABLE_XET=1
for m in VoiceDesign Base; do
  venv/bin/python -c "import sys;from huggingface_hub import snapshot_download as s;s('Qwen/Qwen3-TTS-12Hz-1.7B-$m',local_dir='$m')"
done
echo ready
