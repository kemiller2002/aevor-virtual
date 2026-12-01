#!/usr/bin/env bash
# ./dev doctor: what this machine has, what it lacks, and the command that fixes it.
# Exit 1 when something needed to build or run is missing; optional tools only warn.

ok_count=0
missing_count=0

report_ok() { printf '  ok       %s\n' "$*"; ok_count=$((ok_count + 1)); }
report_missing() { printf '  MISSING  %s\n' "$1"; printf '           fix: %s\n' "$2"; missing_count=$((missing_count + 1)); }
report_warn() { printf '  note     %s\n' "$1"; [ -z "${2:-}" ] || printf '           %s\n' "$2"; }

# major.minor.patch of the first version-looking text in $1.
numeric_version() { echo "$1" | sed -n 's/^[^0-9]*\([0-9][0-9]*\(\.[0-9][0-9]*\)*\).*/\1/p' | head -n 1; }
major_of() { echo "${1%%.*}"; }

pinned_sdk() { sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' "$DEV_ROOT/global.json" | head -n 1; }

# True when version $1 is at least $2, comparing dotted numbers.
at_least() {
  local a="$1" b="$2" i x y
  for i in 1 2 3; do
    x="$(echo "$a" | cut -d. -f"$i")"; y="$(echo "$b" | cut -d. -f"$i")"
    x="${x:-0}"; y="${y:-0}"
    [ "$x" -gt "$y" ] && return 0
    [ "$x" -lt "$y" ] && return 1
  done
  return 0
}

check_dotnet() {
  local pinned installed
  pinned="$(pinned_sdk)"
  if ! have dotnet; then
    report_missing ".NET SDK $pinned (global.json)" "install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 (or your package manager's dotnet-sdk-10.0)"
    return
  fi
  installed="$(dotnet_version)"
  if [ -z "$installed" ]; then
    report_missing ".NET SDK $pinned (global.json): none installed satisfies it" "install the .NET 10 SDK; installed SDKs: $(dotnet --list-sdks 2>/dev/null | tr '\n' ' ')"
  elif [ "$(major_of "$installed")" != "$(major_of "$pinned")" ] || ! at_least "$installed" "$pinned"; then
    report_missing ".NET SDK $installed does not meet global.json $pinned" "install .NET SDK $(major_of "$pinned").0 at $pinned or a later feature band"
  else
    report_ok ".NET SDK $installed (global.json pins $pinned, roll-forward latestFeature)"
  fi
}

check_node() {
  local found major
  if ! have node; then
    report_missing "Node.js 22 or later (CI uses 22)" "install Node 22 LTS from https://nodejs.org or with your version manager"
  else
    found="$(numeric_version "$(node --version)")"
    major="$(major_of "$found")"
    if [ "$major" -lt 22 ]; then
      report_missing "Node.js $found is older than 22 (CI uses 22; Limen requires >=22)" "install Node 22 LTS"
    else
      report_ok "Node.js $found"
    fi
  fi
  if have npm; then report_ok "npm $(npm --version)"; else report_missing "npm" "it ships with Node.js"; fi
}

check_tool() { # <command> <why> <fix> [required|optional]
  if have "$1"; then
    report_ok "$1"
  elif [ "${4:-required}" = "required" ]; then
    report_missing "$1 ($2)" "$3"
  else
    report_warn "$1 not found ($2)" "$3"
  fi
}

check_browser() {
  local path
  for path in "${PLAYWRIGHT_BROWSERS_PATH:-}" /opt/pw-browsers "$HOME/.cache/ms-playwright" "$HOME/Library/Caches/ms-playwright"; do
    [ -n "$path" ] && [ -d "$path" ] && ls "$path" 2>/dev/null | grep -qi chromium && { report_ok "Playwright Chromium (in $path)"; return; }
  done
  report_warn "no Playwright Chromium found (needed by ./dev test browser and the mock specs)" "run: npx playwright install chromium   (after ./dev build)"
}

check_state() {
  if [ -d "$DEV_ROOT/node_modules/@echelon-foundry/limen" ]; then
    report_ok "npm dependencies installed"
  else
    report_warn "npm dependencies are not installed" "./dev build installs them (npm ci)"
  fi
  if [ -f "$DEV_ROOT/build/wasm/wwwroot/_framework/dotnet.js" ]; then
    report_ok "WebAssembly engine published (build/wasm)"
  else
    report_warn "the WebAssembly engine is not published yet" "./dev build publishes it"
  fi
  if [ -f "$DEV_ROOT/.env" ]; then report_ok ".env present (local settings; values are never printed)"; else report_warn "no .env: defaults apply" "optional: cp .env.example .env"; fi
  local port
  for port in "$DEFAULT_RUN_PORT" "$DEFAULT_MOCK_PORT"; do
    if port_busy "$port"; then report_warn "port $port is in use" "./dev run and ./dev ui mock take --port <n>"; fi
  done
}

dev_doctor() {
  load_env
  echo "Aevor Virtual: checking this machine ($(uname -s) $(uname -m))"
  echo
  echo "Needed to build, run and test"
  check_dotnet
  check_node
  check_tool git "version control" "install git"
  check_tool curl "./dev run and ./dev ui mock probe the host with it" "install curl"
  check_tool python3 "the requirements catalogue check in ./dev test" "install Python 3"
  echo
  echo "Needed only for browser tests and the database"
  check_browser
  check_tool psql "./dev db and the parity test" "install the PostgreSQL 16 client (postgresql-client-16)" optional
  echo
  echo "State of this checkout"
  check_state
  echo
  if [ "$missing_count" -gt 0 ]; then
    echo "$missing_count required item(s) missing, $ok_count ok."
    return 1
  fi
  echo "Ready: $ok_count checks ok. Next: ./dev build"
}
