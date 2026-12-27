#!/usr/bin/env bash
# One-time preparation of a fresh Ubuntu 24.04 VPS for AI Arena. Run as root:
#   bash setup-vps.sh
# Installs Docker from the Ubuntu packages, opens only SSH, HTTP and HTTPS, turns on
# automatic security updates, and installs a watchdog that restarts the server when
# /health keeps failing.
set -euo pipefail

if [[ $EUID -ne 0 ]]; then
  echo "Run as root (sudo bash setup-vps.sh)." >&2
  exit 1
fi

APP_DIR=/opt/ai-arena

echo "== Packages"
apt-get update
DEBIAN_FRONTEND=noninteractive apt-get install -y ufw unattended-upgrades curl git python3
# Some images (Hostinger's among them) ship Docker CE from Docker's own repository; its
# containerd.io conflicts with Ubuntu's docker.io, so install Docker only when missing.
if command -v docker > /dev/null && docker compose version > /dev/null 2>&1; then
  echo "Docker already installed: $(docker --version)"
else
  DEBIAN_FRONTEND=noninteractive apt-get install -y docker.io docker-compose-v2
fi
systemctl enable --now docker

echo "== Automatic security updates"
cat > /etc/apt/apt.conf.d/20auto-upgrades <<'EOF'
APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";
EOF

echo "== Firewall: SSH, HTTP, HTTPS, and 8081 (uat on the IP)"
ufw default deny incoming
ufw default allow outgoing
ufw allow OpenSSH
ufw allow 80/tcp
ufw allow 443/tcp
ufw allow 443/udp
ufw allow 8081/tcp
ufw --force enable

echo "== Application folder"
mkdir -p "$APP_DIR/backups"

echo "== Network shared with the front door (HTTPS, a project of its own: /opt/vitrine)"
docker network inspect vitrine-arena > /dev/null 2>&1 || docker network create vitrine-arena

echo "== Health watchdog"
cat > /usr/local/bin/ai-arena-watchdog <<EOF
#!/usr/bin/env bash
# Restarts an AI Arena server after 3 failed /health checks in a row (one a minute).
# An interrupted match is resumed when the server starts again.
STATE=/var/lib/ai-arena-watchdog
mkdir -p "\$STATE"
for target in 8080:app-prd 8082:app-uat; do
  port=\${target%%:*}
  service=\${target#*:}
  if curl -fsS --max-time 15 "http://127.0.0.1:\$port/health" > /dev/null; then
    echo 0 > "\$STATE/\$service"
    continue
  fi
  failures=\$(( \$(cat "\$STATE/\$service" 2>/dev/null || echo 0) + 1 ))
  echo "\$failures" > "\$STATE/\$service"
  if (( failures >= 3 )); then
    logger -t ai-arena-watchdog "\$service health failing \$failures times, restarting it"
    docker compose -f $APP_DIR/deploy/docker-compose.prod.yml restart "\$service"
    echo 0 > "\$STATE/\$service"
  fi
done
EOF
chmod 755 /usr/local/bin/ai-arena-watchdog
cat > /etc/cron.d/ai-arena-watchdog <<'EOF'
# Skipped while the server is not deployed yet: curl fails, then restart does nothing.
* * * * * root /usr/local/bin/ai-arena-watchdog
EOF

echo "== Deployments from git (branch deploy)"
source_dir=$(mktemp -d)
git clone -q --depth 1 https://github.com/MaelLyon/AiArena.git "$source_dir"
bash "$source_dir/deploy/install-pull-deploy.sh"
rm -rf "$source_dir"

echo
echo "Done. Next, from your computer: ./scripts/deploy-vps.ps1 -Server root@<vps-ip>"
echo "Then on the VPS: create $APP_DIR/deploy/.env from deploy/.env.example (chmod 600)."
