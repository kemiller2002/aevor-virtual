#!/usr/bin/env bash
# Shared helpers for ./dev (WI-0210). Source it; do not run it.
# Works with bash 3.2 (macOS) and later: no associative arrays, no mapfile.
# Nothing here prints a setting's value: a connection string holds a password.

say() { echo "dev: $*" >&2; }
die() { echo "dev: $*" >&2; exit 1; }

DEV_OUT="${DEV_ROOT:?}/build/dev"
DEV_SITE="$DEV_OUT/site"
DEFAULT_RUN_PORT=5088
DEFAULT_MOCK_PORT=5089

# The local configuration mechanism is the host's own: AEVOR__* environment
# variables (deploy/start.sh, Settings.fs). `.env` at the repository root, which
# .gitignore already excludes, may set them for local work; see .env.example.
# Lines are NAME=value, read as text and never executed. The environment wins.
load_env() {
  [ -f "$DEV_ROOT/.env" ] || return 0
  local line name value
  while IFS= read -r line || [ -n "$line" ]; do
    case "$line" in '' | '#'*) continue ;; esac
    name="${line%%=*}"
    value="${line#*=}"
    case "$name" in *[!A-Z0-9_]* | '' | [0-9]*) continue ;; esac
    case "$value" in \"*\") value="${value#\"}"; value="${value%\"}" ;; \'*\') value="${value#\'}"; value="${value%\'}" ;; esac
    if [ -z "${!name+x}" ]; then export "$name=$value"; fi
  done < "$DEV_ROOT/.env"
}

have() { command -v "$1" >/dev/null 2>&1; }

# True when something already listens on 127.0.0.1:<port>.
port_busy() { (exec 3<>"/dev/tcp/127.0.0.1/$1") 2>/dev/null; }

# The SDK global.json pins, or nothing when dotnet cannot satisfy it.
dotnet_version() { (cd "$DEV_ROOT" && dotnet --version 2>/dev/null) || true; }

# Waits up to $2 seconds for GET <url> to answer 2xx; fails early if pid $3 exits.
wait_http() {
  local url="$1" seconds="$2" pid="${3:-}" i=0
  while [ "$i" -lt $((seconds * 2)) ]; do
    if curl -fsS -o /dev/null --max-time 2 "$url" 2>/dev/null; then return 0; fi
    if [ -n "$pid" ] && ! kill -0 "$pid" 2>/dev/null; then return 1; fi
    sleep 0.5
    i=$((i + 1))
  done
  return 1
}

# Starts a process in the background and remembers its pid for cleanup.
HOST_PID=""
stop_host() {
  local pid="$HOST_PID" i=0
  HOST_PID=""
  [ -n "$pid" ] || return 0
  kill -0 "$pid" 2>/dev/null || return 0
  kill -TERM "$pid" 2>/dev/null || true
  while kill -0 "$pid" 2>/dev/null && [ "$i" -lt 40 ]; do sleep 0.25; i=$((i + 1)); done
  if kill -0 "$pid" 2>/dev/null; then kill -KILL "$pid" 2>/dev/null || true; fi
  wait "$pid" 2>/dev/null || true
}

# Builds the one-origin site the host serves: the page, the engine, the design
# system and Limen, as symbolic links so an edit shows on reload.
assemble_site() {
  rm -rf "$DEV_SITE"
  mkdir -p "$DEV_SITE/src" "$DEV_SITE/build/wasm/wwwroot" "$DEV_SITE/node_modules/@echelon-foundry"
  ln -s "$DEV_ROOT/src/kernel" "$DEV_SITE/src/kernel"
  ln -s "$DEV_ROOT/build/wasm/wwwroot/_framework" "$DEV_SITE/build/wasm/wwwroot/_framework"
  local package
  for package in design-system print-components limen; do
    ln -s "$DEV_ROOT/node_modules/@echelon-foundry/$package" "$DEV_SITE/node_modules/@echelon-foundry/$package"
  done
  cat > "$DEV_SITE/index.html" <<'HTML'
<!doctype html>
<meta charset="utf-8">
<meta http-equiv="refresh" content="0; url=src/kernel/index.html">
<title>Aevor Virtual</title>
<a href="src/kernel/index.html">Open Aevor Virtual</a>
HTML
}

server_dll() { echo "$DEV_ROOT/src/Aevor.Server/bin/Release/net10.0/Aevor.Server.dll"; }

# Runs the host and returns once it answers /health, or explains why not.
#   start_host <label> <port> <logfile> [NAME=value ...]   (extra environment)
start_host() {
  local label="$1" port="$2" log="$3"
  shift 3
  mkdir -p "$(dirname "$log")"
  if port_busy "$port"; then
    die "port $port is already in use. Stop what is using it, or choose another with --port <n>."
  fi
  [ -f "$(server_dll)" ] || die "the host is not built. Run ./dev build first."
  [ -d "$DEV_SITE" ] || die "the site is not assembled. Run ./dev build first."
  env "$@" ASPNETCORE_URLS="http://127.0.0.1:$port" AEVOR__SITE__ROOT="$DEV_SITE" DOTNET_NOLOGO=1 \
    dotnet "$(server_dll)" > "$log" 2>&1 &
  HOST_PID=$!
  if ! wait_http "http://127.0.0.1:$port/health" 90 "$HOST_PID"; then
    echo "dev: the $label host did not start. Last lines of its log ($log):" >&2
    tail -n 25 "$log" >&2 || true
    if grep -q "cannot start" "$log" 2>/dev/null; then
      echo "dev: the host refused its configuration (above). Fix the named setting in .env or the environment; see .env.example." >&2
    elif grep -qi "address already in use" "$log" 2>/dev/null; then
      echo "dev: port $port is taken. Try --port <n>." >&2
    fi
    stop_host
    exit 1
  fi
}
