#!/usr/bin/env bash
# Install a Playwright browser's OS libraries, robust to a slow or failing apt
# mirror: tools/ci/install-browser-deps.sh <firefox|webkit>
#
# 1. Downloaded .deb files are kept in $APT_ARCHIVE_CACHE (default
#    ~/.cache/aevor-apt-archives), which the workflow restores and saves with
#    actions/cache keyed on the Playwright version and runner image. On a cache
#    hit apt finds the packages locally and downloads nothing.
# 2. apt is told to retry, to fetch in access order and to give up on a stalled
#    connection quickly (Acquire::Retries/Queue-Mode/Timeout).
# 3. The install runs in bounded attempts (default 3 x 240 s). Each attempt
#    starts with its own `apt-get update` (Playwright's install-deps does it),
#    so a retry never reuses a half-fetched index. Packages already downloaded
#    stay in the archive directory, so a retry resumes rather than restarts.
# 4. Each attempt runs in its own session (setsid) under `timeout
#    --kill-after`. Because apt-get runs under sudo, in a session of its own
#    that a timeout does not reach, anything still holding the dpkg lock
#    afterwards is terminated; the script then waits (bounded) for the lock
#    to be free and runs `dpkg --configure -a` before the next attempt. Lock
#    files are never deleted.
# A real failure (every attempt fails) exits non-zero with an ::error:: line.
# Tunables: DEPS_ATTEMPTS, DEPS_ATTEMPT_SECONDS, DEPS_RETRY_DELAY,
# DEPS_LOCK_WAIT (default 60 s), DEPS_LOCK_FILE (default
# /var/lib/dpkg/lock-frontend), DEPS_CONFIGURE_COMMAND (default
# "sudo dpkg --configure -a"), DEPS_COMMAND (default "npx playwright
# install-deps"); tests replace the last three.
set -uo pipefail

browser="${1:?usage: install-browser-deps.sh <browser>}"
cache="${APT_ARCHIVE_CACHE:-$HOME/.cache/aevor-apt-archives}"
attempts="${DEPS_ATTEMPTS:-3}"
per_attempt="${DEPS_ATTEMPT_SECONDS:-240}"
delay="${DEPS_RETRY_DELAY:-10}"
command_line="${DEPS_COMMAND:-npx playwright install-deps}"
lock_file="${DEPS_LOCK_FILE:-/var/lib/dpkg/lock-frontend}"
lock_wait="${DEPS_LOCK_WAIT:-60}"
configure_command="${DEPS_CONFIGURE_COMMAND:-sudo dpkg --configure -a}"

mkdir -p "$cache/partial"
cached() { find "$cache" -maxdepth 1 -name '*.deb' | wc -l; }
before="$(cached)"
echo "apt archive cache: $before package file(s) present before the install ($cache)"

sudo tee /etc/apt/apt.conf.d/99-ci-network > /dev/null <<APT
Acquire::Retries "5";
Acquire::Queue-Mode "access";
Acquire::http::Timeout "20";
Acquire::https::Timeout "20";
DPkg::Lock::Timeout "60";
Dir::Cache::Archives "$cache";
APT::Keep-Downloaded-Packages "true";
APT

# apt runs as root; the cache is saved by the runner user.
hand_back() { sudo chown -R "$(id -u):$(id -g)" "$cache" 2>/dev/null || true; }
trap hand_back EXIT

# PIDs of processes that have the dpkg lock file open.
lock_holders() {
  sudo find /proc/[0-9]*/fd -maxdepth 1 -lname "$lock_file" 2>/dev/null | sed -n 's|^/proc/\([0-9]*\)/fd/.*|\1|p' | sort -un
}

# After a failed attempt: end whatever still holds the dpkg lock (a surviving
# apt-get from a timed-out attempt), wait for the lock to be free, and finish
# any half-configured packages. Never deletes a lock file.
recover_dpkg() {
  local holders deadline
  holders="$(lock_holders)"
  if [ -n "$holders" ]; then
    # shellcheck disable=SC2086
    echo "::warning::Ending leftover process(es) holding $lock_file: $(echo $holders | tr '\n' ' ')" >&2
    # shellcheck disable=SC2086
    sudo kill -TERM $holders 2>/dev/null || true
    sleep 5
    holders="$(lock_holders)"
    # shellcheck disable=SC2086
    [ -z "$holders" ] || sudo kill -KILL $holders 2>/dev/null || true
  fi
  deadline=$((SECONDS + lock_wait))
  while [ -n "$(lock_holders)" ] && [ "$SECONDS" -lt "$deadline" ]; do sleep 1; done
  if [ -n "$(lock_holders)" ]; then
    echo "::warning::$lock_file is still held after ${lock_wait}s; the next attempt will wait for it." >&2
    return 0
  fi
  # shellcheck disable=SC2086
  timeout 120 $configure_command || echo "::warning::dpkg --configure -a did not finish cleanly; continuing." >&2
}

attempt=1
while true; do
  echo "attempt $attempt of $attempts: installing $browser's OS dependencies (limit ${per_attempt}s)"
  # shellcheck disable=SC2086
  # Own session, so a timeout reaches the whole tree where it can; --kill-after
  # follows TERM with KILL.
  setsid --wait timeout --kill-after=15s "$per_attempt" $command_line "$browser"
  status=$?
  if [ "$status" -eq 0 ]; then
    after="$(cached)"
    if [ "$before" -gt 0 ] && [ "$after" -le "$before" ]; then
      echo "OS dependencies installed from the apt archive cache (no new downloads; $after file(s))."
    else
      echo "OS dependencies installed; $((after - before)) package file(s) downloaded and will be cached."
    fi
    exit 0
  fi
  if [ "$attempt" -ge "$attempts" ]; then
    echo "::error::Installing $browser's OS dependencies failed after $attempt attempt(s) of up to ${per_attempt}s (last exit $status): the apt mirror is unreachable or the packages are missing." >&2
    exit 1
  fi
  echo "::warning::Installing $browser's OS dependencies failed (exit $status) on attempt $attempt of $attempts; retrying in ${delay}s with a fresh apt-get update." >&2
  recover_dpkg
  sleep "$delay"
  attempt=$((attempt + 1))
done
