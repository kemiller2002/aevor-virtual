#!/usr/bin/env bash
# Probes a running host (AV-079): /health (process up) and /health/ready
# (database answers and the schema is migrated).
#
#   deploy/healthcheck.sh <base-url>        AEVOR_HEALTH_WAIT=<seconds> retries
set -uo pipefail
base="${1:-}"
[ -n "$base" ] || { echo "deploy: usage: healthcheck.sh <base-url>" >&2; exit 2; }
deadline=$((SECONDS + ${AEVOR_HEALTH_WAIT:-0}))
while :; do
  live=$(curl -sS --max-time 5 "$base/health" 2>/dev/null || true)
  ready=$(curl -sS --max-time 5 "$base/health/ready" 2>/dev/null || true)
  if [ "$live" = "ok" ] && [ "$ready" = "ready" ]; then echo "deploy: healthy" >&2; exit 0; fi
  [ "$SECONDS" -lt "$deadline" ] || { echo "deploy: unhealthy (live='${live:-none}' ready='${ready:-none}')" >&2; exit 1; }
  sleep 1
done
