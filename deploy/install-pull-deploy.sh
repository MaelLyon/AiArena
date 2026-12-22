#!/usr/bin/env bash
# Installs the deployments from git on the VPS, once, as root: see deploy/pull-deploy.sh, which
# must be next to this file. Safe to run again.
set -euo pipefail

command -v git > /dev/null && command -v python3 > /dev/null \
  || { apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y git python3; }
install -m 755 "$(dirname "$0")/pull-deploy.sh" /usr/local/bin/ai-arena-deploy

cat > /etc/systemd/system/ai-arena-deploy.service <<'UNIT'
[Unit]
Description=Deploy AI Arena when the branch "deploy" has a new request
Wants=network-online.target
After=network-online.target docker.service

[Service]
Type=oneshot
ExecStart=/usr/local/bin/ai-arena-deploy
# A deployment builds, then may wait two hours for the end of a match.
TimeoutStartSec=infinity
UNIT
cat > /etc/systemd/system/ai-arena-deploy.timer <<'UNIT'
[Unit]
Description=Look for a deployment of AI Arena every minute

[Timer]
OnBootSec=1min
OnUnitInactiveSec=1min

[Install]
WantedBy=timers.target
UNIT
systemctl daemon-reload
systemctl enable --now ai-arena-deploy.timer
systemctl start --no-block ai-arena-deploy.service
echo "Deployments from git installed."
