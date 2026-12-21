#!/bin/bash
# Streams the AI Arena channel page to Twitch. The container stops when any of its programs
# stops (or after STREAM_RESTART_HOURS, to clear a slowly growing browser), and Docker
# restarts it: the stream is back after a few seconds.
set -uo pipefail

: "${STREAM_URL:=http://app-prd:8080/#/stream}"
: "${STREAM_WIDTH:=1280}"
: "${STREAM_HEIGHT:=720}"
: "${STREAM_FPS:=15}"
: "${STREAM_BITRATE:=2500k}"
: "${STREAM_PRESET:=superfast}"
: "${STREAM_RESTART_HOURS:=12}"
: "${TWITCH_INGEST:=rtmp://live.twitch.tv/app}"
# For a test: a file path or another RTMP address in place of Twitch.
: "${STREAM_OUTPUT:=}"

if [ -z "$STREAM_OUTPUT" ]; then
  if [ -z "${TWITCH_STREAM_KEY:-}" ]; then
    echo "TWITCH_STREAM_KEY is not set in deploy/.env: nothing to stream." >&2
    sleep 3600
    exit 1
  fi
  STREAM_OUTPUT="$TWITCH_INGEST/$TWITCH_STREAM_KEY"
fi

# Waits for the site, so the first frames are not an error page.
for _ in $(seq 1 60); do
  curl -fsS --max-time 5 "${STREAM_URL%%#*}" > /dev/null && break
  sleep 5
done

export DISPLAY=:99
rm -f /tmp/.X99-lock
Xvfb :99 -screen 0 "${STREAM_WIDTH}x${STREAM_HEIGHT}x24" -nolisten tcp 2> /dev/null &
pids=($!)
sleep 2

# --no-sandbox: Docker's default seccomp profile blocks Chromium's sandbox; the browser runs
# as an unprivileged user and only opens our own page.
chromium --no-sandbox --kiosk --no-first-run --no-default-browser-check --disable-gpu \
  --disable-dev-shm-usage --disable-features=Translate,MediaRouter --disable-infobars \
  --hide-scrollbars --noerrdialogs --lang=fr --accept-lang=fr-FR,fr --autoplay-policy=no-user-gesture-required \
  --window-position=0,0 --window-size="${STREAM_WIDTH},${STREAM_HEIGHT}" \
  --user-data-dir=/tmp/chromium "$STREAM_URL" > /tmp/chromium.log 2>&1 &
pids+=($!)
sleep 8

# Twitch wants an audio track: a silent one. Keyframe every 2 s, constant bitrate.
ffmpeg -hide_banner -loglevel warning -nostdin \
  -thread_queue_size 512 -f x11grab -draw_mouse 0 -framerate "$STREAM_FPS" -video_size "${STREAM_WIDTH}x${STREAM_HEIGHT}" -i :99 \
  -f lavfi -i anullsrc=channel_layout=stereo:sample_rate=44100 \
  -c:v libx264 -preset "$STREAM_PRESET" -tune zerolatency -pix_fmt yuv420p \
  -b:v "$STREAM_BITRATE" -maxrate "$STREAM_BITRATE" -bufsize "$STREAM_BITRATE" -g $((STREAM_FPS * 2)) \
  -c:a aac -b:a 96k -ar 44100 \
  ${STREAM_DURATION:+-t "$STREAM_DURATION"} \
  -f flv "$STREAM_OUTPUT" &
pids+=($!)
echo "Streaming ${STREAM_URL} in ${STREAM_WIDTH}x${STREAM_HEIGHT} at ${STREAM_FPS} fps."

( sleep $((STREAM_RESTART_HOURS * 3600)); echo "Scheduled restart."; kill "${pids[@]}" 2> /dev/null ) &
wait -n "${pids[@]}"
status=$?
kill "${pids[@]}" 2> /dev/null
exit $status
