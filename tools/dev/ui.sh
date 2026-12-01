#!/usr/bin/env bash
# ./dev ui mock [scenario] [--port N] [--no-build]
# The real page and the real host, over the mock table (docs/development/local.md):
# in-memory only, no PostgreSQL, no authentication, nothing leaves loopback.

dev_ui_mock() {
  load_env
  local port="$DEFAULT_MOCK_PORT" build=1 scenario=""
  while [ "$#" -gt 0 ]; do
    case "$1" in
      --port) port="${2:?--port needs a number}"; shift 2 ;;
      --no-build) build=0; shift ;;
      -*) die "unknown option '$1'. Usage: ./dev ui mock [scenario] [--port N] [--no-build]" ;;
      *) scenario="$1"; shift ;;
    esac
  done

  # shellcheck source=/dev/null
  source "$DEV_ROOT/tools/dev/build.sh"
  if [ "$build" -eq 1 ] || [ ! -f "$(server_dll)" ] || [ ! -d "$DEV_SITE" ]; then dev_build; fi

  trap 'stop_host' EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM

  local log="$DEV_OUT/mock.log" base="http://127.0.0.1:$port"
  # A mock host never sees a database setting, whatever .env holds.
  start_host "mock" "$port" "$log" -u AEVOR__DATABASE AEVOR__STORE=memory AEVOR__MOCK=1

  if [ -n "$scenario" ] && ! curl -fsS -o /dev/null "$base/api/mock/scenarios/$scenario/state"; then
    stop_host
    die "no mock scenario is named '$scenario'. Scenarios: $(curl -fsS "$base/api/mock/scenarios" 2>/dev/null | python3 -c 'import json,sys; print(", ".join(s["Key"] for s in json.load(sys.stdin)))' 2>/dev/null || echo 'see docs/development/local.md')"
  fi
  echo
  echo "Mock table is running: a mock environment, not a real session. Log: $log"
  local shown
  for shown in ${scenario:-table reactions offer faults phone}; do
    echo
    echo "  $shown"
    echo "    GM     $base/?mock=$shown&seat=gm"
    echo "    Ann    $base/?mock=$shown&seat=p1"
    echo "    Bo     $base/?mock=$shown&seat=p2"
    echo "    reset  add &reset=1 to any address above, or: curl -X POST $base/api/mock/scenarios/$shown/reset"
  done
  echo
  echo "  Use a separate browser profile (or private window) per seat. Stop: Ctrl-C."
  wait "$HOST_PID" || true
}
