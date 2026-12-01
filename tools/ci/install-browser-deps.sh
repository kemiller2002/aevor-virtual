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
#    so a retry never reuses a half-fetched index.
# A real failure (every attempt fails) exits non-zero with an ::error:: line.
# Tunables: DEPS_ATTEMPTS, DEPS_ATTEMPT_SECONDS, DEPS_RETRY_DELAY,
# DEPS_COMMAND (default "npx playwright install-deps"; tests replace it).
set -uo pipefail

browser="${1:?usage: install-browser-deps.sh <browser>}"
cache="${APT_ARCHIVE_CACHE:-$HOME/.cache/aevor-apt-archives}"
attempts="${DEPS_ATTEMPTS:-3}"
per_attempt="${DEPS_ATTEMPT_SECONDS:-240}"
delay="${DEPS_RETRY_DELAY:-10}"
command_line="${DEPS_COMMAND:-npx playwright install-deps}"

mkdir -p "$cache/partial"
cached() { find "$cache" -maxdepth 1 -name '*.deb' | wc -l; }
before="$(cached)"
echo "apt archive cache: $before package file(s) present before the install ($cache)"

sudo tee /etc/apt/apt.conf.d/99-ci-network > /dev/null <<APT
Acquire::Retries "5";
Acquire::Queue-Mode "access";
Acquire::http::Timeout "20";
Acquire::https::Timeout "20";
Dir::Cache::Archives "$cache";
APT::Keep-Downloaded-Packages "true";
APT

# apt runs as root; the cache is saved by the runner user.
hand_back() { sudo chown -R "$(id -u):$(id -g)" "$cache" 2>/dev/null || true; }
trap hand_back EXIT

attempt=1
while true; do
  echo "attempt $attempt of $attempts: installing $browser's OS dependencies (limit ${per_attempt}s)"
  # shellcheck disable=SC2086
  timeout "$per_attempt" $command_line "$browser"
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
  sudo rm -rf "$cache/partial"/* 2>/dev/null || true
  sleep "$delay"
  attempt=$((attempt + 1))
done
