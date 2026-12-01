#!/usr/bin/env bash
# Run a command, retrying it on failure: tools/ci/retry.sh <command> [args...]
#
# GitHub release-asset downloads intermittently fail with HTTP 618
# (jwt:expired). npm treats 618 as final, so npm's own fetch retries do not
# help; retrying the whole install does. Attempts and the first delay can be
# tuned with RETRY_ATTEMPTS (default 4) and RETRY_DELAY seconds (default 5,
# doubling each time).
set -uo pipefail

attempts="${RETRY_ATTEMPTS:-4}"
delay="${RETRY_DELAY:-5}"

attempt=1
until "$@"; do
  status=$?
  if [ "$attempt" -ge "$attempts" ]; then
    echo "::error::'$*' failed after $attempt attempt(s) (last exit $status)." >&2
    exit "$status"
  fi
  echo "::warning::'$*' failed (exit $status), attempt $attempt of $attempts; retrying in ${delay}s." >&2
  sleep "$delay"
  delay=$((delay * 2))
  attempt=$((attempt + 1))
done
