#!/usr/bin/env bash
# Runs the worker that does the Claude work of calm-news on this machine's subscription. Ctrl+C stops it.
#   scripts/worker.sh          for the server in Azure (needs az login)
#   scripts/worker.sh local    for a local server, which it also starts (needs Docker and OPENAI_API_KEY in .env)
#   scripts/worker.sh [local] --stats    the same with live statistics; next to a worker that already runs, only the statistics
# CALM_CONCURRENCY sets how many requests run at once (1 to 16, default 4).
# Safe to repeat: a worker that already runs is left alone and the key is generated only once.
set -euo pipefail
cd "$(dirname "$0")/.."

GROUP=rg-calmnews
LOCAL_URL=http://localhost:5080
OUTPUT=src/CalmNews.Worker/bin/Release/net10.0
# Apart, because a build must not replace the files of a running worker.
STATS_OUTPUT=src/CalmNews.Worker/bin/Stats
# The worker writes here while the statistics have the screen.
WORKER_LOG=src/CalmNews.Worker/bin/worker.log
USAGE="Usage: scripts/worker.sh [azure|local] [--stats]"

fail() { echo "$1" >&2; exit 1; }
need() { command -v "$1" >/dev/null || fail "$1 is not installed or not in PATH."; }

running_worker() { pgrep -u "$(id -u)" -f '/net10\.0/CalmNews\.Worker$' | head -n 1 || true; }

# Two workers would keep ending each other's claims.
leave_if_running() {
  local pid
  pid=$(running_worker)
  [ -z "$pid" ] || { echo "The worker already runs (process $pid). Stop it with: kill $pid"; exit 0; }
}

use_azure() {
  need az
  az account show --output none 2>/dev/null || fail "Log in to Azure first: az login"
  local vault host stored
  vault=$(az keyvault list --resource-group "$GROUP" --query '[0].name' --output tsv)
  host=$(az webapp list --resource-group "$GROUP" --query '[0].defaultHostName' --output tsv)
  [ -n "$vault" ] && [ -n "$host" ] || fail "Nothing is deployed in $GROUP. Run infra/deploy.sh first."
  stored=$(az keyvault secret list --vault-name "$vault" --query '[].name' --output tsv)
  grep -qx 'Worker--Key' <<<"$stored" || fail "The server has no worker key yet. Run infra/deploy.sh once, then this script again."
  CALM_SERVER_URL=https://$host
  CALM_WORKER_KEY=$(az keyvault secret show --vault-name "$vault" --name Worker--Key --query value --output tsv)
}

stored_key() { sed -n 's/^WORKER_KEY=//p' .env | tail -n 1; }

watch_local() {
  CALM_SERVER_URL=$LOCAL_URL
  CALM_WORKER_KEY=$(stored_key 2>/dev/null)
  [ -n "$CALM_WORKER_KEY" ] || fail "There is no worker key in .env. Run scripts/worker.sh local first."
}

use_local() {
  need docker
  need curl
  grep -q '^OPENAI_API_KEY=.' .env 2>/dev/null || fail "Put OPENAI_API_KEY into .env first."
  [ -n "$(stored_key)" ] || printf '\nWORKER_KEY=%s\n' "$(openssl rand -hex 24)" >> .env
  CALM_SERVER_URL=$LOCAL_URL
  CALM_WORKER_KEY=$(stored_key)
  # Without the fallback, a local run never pays for Claude.
  WORKER_KEY=$CALM_WORKER_KEY JOBS_ENABLED=true API_FALLBACK=${API_FALLBACK:-false} docker compose up --build --detach
  curl --fail --silent --show-error --output /dev/null --retry 30 --retry-delay 2 --retry-all-errors "$LOCAL_URL/health" \
    || fail "The local server does not answer. See: docker compose logs app"
}

TARGET=
IS_STATS=false
for argument in "$@"; do
  case $argument in
    --stats) IS_STATS=true ;;
    azure | local) [ -z "$TARGET" ] || fail "$USAGE"; TARGET=$argument ;;
    *) fail "$USAGE" ;;
  esac
done
TARGET=${TARGET:-azure}

build() { dotnet build src/CalmNews.Worker -c Release --output "$1" --verbosity quiet --nologo; }

WORKER_PID=

stop_worker() {
  if kill "$WORKER_PID" 2>/dev/null; then
    echo "Stopping the worker."
    wait "$WORKER_PID" || true
  else
    echo "The worker ended before the statistics did. The end of $WORKER_LOG:" >&2
    tail -n 5 "$WORKER_LOG" >&2
  fi
}

start_worker_in_background() {
  # A process group of its own: Ctrl+C would otherwise reach the worker twice, and the second signal ends it at once.
  set -m
  "$PWD/$OUTPUT/CalmNews.Worker" >"$WORKER_LOG" 2>&1 </dev/null &
  WORKER_PID=$!
  set +m
  trap stop_worker EXIT
  trap 'exit 0' INT
  trap 'exit 129' HUP
  trap 'exit 143' TERM

  # A worker that cannot start has to say why before the statistics cover the screen.
  echo "Starting the worker, its log is in $WORKER_LOG"
  until grep -q 'Working for' "$WORKER_LOG"; do
    kill -0 "$WORKER_PID" 2>/dev/null || { trap - EXIT; cat "$WORKER_LOG" >&2; fail "The worker did not start."; }
    sleep 0.5
  done
}

need dotnet
# Redirected statistics are written only once, which is no reason to start a worker.
if $IS_STATS && { [ -n "$(running_worker)" ] || [ ! -t 1 ]; }; then
  # Looking must not start or rebuild the local server.
  if [ "$TARGET" = local ]; then watch_local; else use_azure; fi
  build "$STATS_OUTPUT"
  export CALM_SERVER_URL CALM_WORKER_KEY
  exec "$PWD/$STATS_OUTPUT/CalmNews.Worker" --stats
fi

leave_if_running
need claude
"use_$TARGET"
build "$OUTPUT"
export CALM_SERVER_URL CALM_WORKER_KEY
if $IS_STATS; then
  start_worker_in_background
  # Not exec: the worker has to be stopped afterwards.
  "$PWD/$OUTPUT/CalmNews.Worker" --stats
  exit
fi
exec "$PWD/$OUTPUT/CalmNews.Worker"
