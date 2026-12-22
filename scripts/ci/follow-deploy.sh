#!/usr/bin/env bash
# Follows a deployment (REQUEST, a commit of the branch deploy) on the site's
# /deploy-status.json, until the VPS says it is deployed or failed.
#
# About one GitHub machine in five cannot reach the VPS at all, whatever the port (measured:
# 4 of 20, all with 3.x addresses). Such a machine says reached=false in GITHUB_OUTPUT and
# succeeds, for the next job, on another machine, to take over; the last one (LAST=true) fails.
set -uo pipefail
: "${SITE_URL:?}" "${REQUEST:?}" "${GITHUB_OUTPUT:?}"
MAX_WAIT_MINUTES=${MAX_WAIT_MINUTES:-120}
POLL=${POLL:-15}
TAKE_LIMIT=${TAKE_LIMIT:-600}     # the VPS looks every minute
SILENCE_LIMIT=${SILENCE_LIMIT:-600}  # a restart takes less than a minute

hand_over() {
  if [ "${LAST:-false}" = true ]; then
    echo "::error::$1 The deployment itself may well have succeeded: see $SITE_URL/deploy-status.json"
    exit 1
  fi
  echo "$1 Another machine takes over."
  echo "reached=false" >> "$GITHUB_OUTPUT"
  exit 0
}

read_status() { curl -fsS --max-time 15 "$SITE_URL/deploy-status.json" 2> /dev/null; }

reached=false
for _ in 1 2 3; do
  if read_status > /dev/null; then reached=true; break; fi
  sleep "$POLL"
done
[ "$reached" = true ] || hand_over "This machine cannot reach the site."

start=$(date +%s); heard=$start; idle=$start; shown=
limit=$(( MAX_WAIT_MINUTES * 60 + 45 * 60 ))
while now=$(date +%s); [ $(( now - start )) -lt "$limit" ]; do
  if status=$(read_status); then
    heard=$now
    IFS=$'\t' read -r request state message < <(jq -r '[.request, .state, .message] | @tsv' <<< "$status" 2> /dev/null)
    if [ "${request:-}" = "$REQUEST" ]; then
      idle=$now
      if [ "$message" != "$shown" ]; then echo "$(date -u +%T) $state: $message"; shown=$message; fi
      case "$state" in
        deployed) exit 0 ;;
        failed) jq -r '.log[]?' <<< "$status"; echo "::error::$message"; exit 1 ;;
      esac
    else
      # Still busy with an earlier deployment: ours comes next.
      case "${state:-}" in building|waiting|restarting) idle=$now ;; esac
      if [ $(( now - idle )) -ge "$TAKE_LIMIT" ]; then
        echo "::error::The VPS did not take the request: on the VPS, journalctl -u ai-arena-deploy"
        exit 1
      fi
    fi
  elif [ $(( now - heard )) -ge "$SILENCE_LIMIT" ]; then
    hand_over "The site stopped answering this machine."
  fi
  sleep "$POLL"
done
echo "::error::The deployment did not end in time."
exit 1
