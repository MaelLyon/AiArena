#!/usr/bin/env bash
# Deploys AI Arena from git, on the VPS: a systemd timer runs this every minute (installed by
# deploy/install-pull-deploy.sh). Nothing connects to the VPS: it reads the public repository.
#
# The "Deploy to the VPS" workflow, once the tests pass, puts a request on the branch "deploy":
# a commit with the files of the version to deploy, whose parent is that version, and whose
# message says Force: true|false and Max-Wait-Minutes: N. Each request is handled once: run the
# workflow again to try again. The progress is in deploy-status/deploy-status.json, served by
# the front door (/opt/vitrine) at /deploy-status.json, where the workflow reads it. Logs: journalctl -u ai-arena-deploy
set -euo pipefail

APP_DIR=${APP_DIR:-/opt/ai-arena}
REPO_URL=${REPO_URL:-https://github.com/MaelLyon/AiArena.git}
SELF=${SELF:-/usr/local/bin/ai-arena-deploy}
POLL=${POLL:-3}
STATE_DIR=${STATE_DIR:-/var/lib/ai-arena-deploy}
REPO=$STATE_DIR/repo.git
LAST=$STATE_DIR/last-request
LOG=$STATE_DIR/build.log
STATUS_DIR=$APP_DIR/deploy-status
SOURCES=(src web Dockerfile .dockerignore AiArena.sln Directory.Build.props)

mkdir -p "$STATE_DIR" "$STATUS_DIR"
chmod 755 "$STATUS_DIR"
exec 9> "$STATE_DIR/lock"
flock -n 9 || exit 0

[ -d "$REPO" ] || git init -q --bare "$REPO"
# No request yet, or GitHub out of reach for a moment: the next minute will do.
git -C "$REPO" fetch -q --depth 2 "$REPO_URL" +refs/heads/deploy:refs/heads/deploy 2> /dev/null || exit 0
request=$(git -C "$REPO" rev-parse refs/heads/deploy)
[ "$request" != "$(cat "$LAST" 2> /dev/null || true)" ] || exit 0

commit=$(git -C "$REPO" rev-parse "$request^1")
message=$(git -C "$REPO" log -1 --format=%B "$request")
force=$(sed -n 's/^Force: \(true\|false\)$/\1/p' <<< "$message" | head -n 1)
max_wait=$(sed -n 's/^Max-Wait-Minutes: \([0-9]\{1,4\}\)$/\1/p' <<< "$message" | head -n 1)
force=${force:-false}
max_wait=${max_wait:-120}

# state: building, waiting, restarting, deployed, failed. Read by anyone: no secret in it.
status() {
  echo "$1: $2"
  python3 - "$request" "$commit" "$1" "$2" "${3:-}" > "$STATUS_DIR/.new" <<'PY'
import datetime, json, sys
request, commit, state, message, log = sys.argv[1:6]
lines = open(log, errors="replace").read().splitlines()[-20:] if log else []
print(json.dumps({"request": request, "commit": commit, "state": state, "message": message,
                  "at": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"), "log": lines}))
PY
  chmod 644 "$STATUS_DIR/.new"
  mv "$STATUS_DIR/.new" "$STATUS_DIR/deploy-status.json"
}
fail() { status failed "$@"; exit 1; }
trap 'status failed "Unexpected error on line $LINENO: journalctl -u ai-arena-deploy"' ERR

echo "$request" > "$LAST"
status building "Building ${commit:0:7}."

if [ ! -f "$APP_DIR/deploy/.env" ]; then
  mkdir -p "$APP_DIR/deploy"
  git -C "$REPO" show "$request:deploy/.env.example" > "$APP_DIR/deploy/.env.example"
  fail "deploy/.env is missing on the VPS: create it from deploy/.env.example, then deploy again."
fi

# Old source folders are replaced so that deleted files do not linger; deploy/.env, backups/
# and the Docker volumes are not touched. Unpacked first: a broken download changes nothing.
staging=$(mktemp -d "$APP_DIR/.staging.XXXXXX")
trap 'rm -rf "$staging"' EXIT
git -C "$REPO" archive "$request" "${SOURCES[@]}" deploy | tar -x -C "$staging"
# The version deployed, read by the server: reports tell what each deployment changed.
git -C "$REPO" log -1 --format='%h%x1f%s%x1f%cI' "$commit" \
  | python3 -c 'import json,sys; i,s,d=sys.stdin.read().rstrip("\n").split("\x1f"); print(json.dumps({"id":i,"subject":s,"committedAt":d}))' \
  > "$staging/src/AiArena.Server/version.json"
cd "$APP_DIR"
rm -rf "${SOURCES[@]}"
for item in "${SOURCES[@]}"; do mv "$staging/$item" "$item"; done
cp -a "$staging/deploy/." deploy/
chmod 600 deploy/.env

compose=(docker compose -f deploy/docker-compose.prod.yml)
# Built while the channel still runs: only the restart below interrupts it. The network
# sometimes fails for a moment: three tries.
built=false
for try in 1 2 3; do
  if "${compose[@]}" build > "$LOG" 2>&1; then built=true; break; fi
  echo "Build try $try failed."
  sleep $(( POLL * 5 ))
done
[ "$built" = true ] || fail "The build failed: nothing was restarted." "$LOG"

if [ "$force" != true ]; then
  # Waits for the pause between two matches (or an idle channel): no match is cut. A server
  # that does not answer is not on air.
  # /api/channel starts with the channel's state: {"now":{"status":"Live"|"Intermission"|"Idle",...
  on_air() {
    local body; body=$(curl -fsS --max-time 10 http://127.0.0.1:8080/api/channel 2> /dev/null || true)
    case "$body" in *'"now":{"status":"Live"'*) return 0 ;; *) return 1 ;; esac
  }
  deadline=$(( $(date +%s) + max_wait * 60 ))
  if on_air; then status waiting "Built. A match is on air: waiting for its end."; fi
  while on_air; do
    [ "$(date +%s)" -lt "$deadline" ] || fail "A match was still on air after $max_wait minutes: nothing was restarted."
    sleep "$POLL"
  done
fi

status restarting "Restarting on ${commit:0:7}."
"${compose[@]}" up -d --remove-orphans > "$LOG" 2>&1 || fail "docker compose up failed." "$LOG"
docker image prune -f > /dev/null

# The next deployments follow this version's script (replaced, not rewritten: this one runs).
install -m 755 deploy/pull-deploy.sh "$SELF.new" && mv "$SELF.new" "$SELF"

for _ in $(seq 1 30); do
  if curl -fsS --max-time 10 http://127.0.0.1:8080/health > /dev/null && curl -fsS --max-time 10 http://127.0.0.1:8082/health > /dev/null; then
    # The streamer's browser kept its connection's address: once prd is recreated, that
    # address may belong to uat. A restart makes it look app-prd up again.
    "${compose[@]}" restart streamer > /dev/null 2>&1 || echo "The streamer did not restart."
    status deployed "Deployed ${commit:0:7}."
    exit 0
  fi
  sleep "$POLL"; sleep 2
done
fail "A server does not answer /health: docker compose -f deploy/docker-compose.prod.yml logs app-prd app-uat"
