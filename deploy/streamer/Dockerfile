# Twitch streamer: renders the #/stream page in a headless Chromium on a virtual screen,
# captures that screen with ffmpeg and sends it to Twitch over RTMP.
FROM debian:bookworm-slim

RUN apt-get update \
 && apt-get install -y --no-install-recommends chromium xvfb ffmpeg pulseaudio fonts-noto-core fonts-noto-color-emoji ca-certificates curl \
 && rm -rf /var/lib/apt/lists/* \
 && useradd --create-home streamer \
 && mkdir -p /etc/chromium/policies/managed \
 && echo '{"TranslateEnabled": false, "PasswordManagerEnabled": false, "DefaultBrowserSettingEnabled": false}' > /etc/chromium/policies/managed/stream.json

COPY --chmod=755 stream.sh /usr/local/bin/stream.sh
USER streamer
ENTRYPOINT ["/usr/local/bin/stream.sh"]
