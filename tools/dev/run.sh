#!/usr/bin/env bash
# ./dev run: the real application, one origin for the page and /api.
#   ./dev run [--port N] [--store memory|postgres] [--no-build]
# With AEVOR__DATABASE set (environment or .env) it uses PostgreSQL; run
# ./dev db apply first. Without it, the real host runs over its in-memory store
# (Aevor:Store=memory): every rule and visibility check is real, nothing is kept.

dev_run() {
  load_env
  local port="$DEFAULT_RUN_PORT" store="" build=1
  while [ "$#" -gt 0 ]; do
    case "$1" in
      --port) port="${2:?--port needs a number}"; shift 2 ;;
      --store) store="${2:?--store needs memory or postgres}"; shift 2 ;;
      --no-build) build=0; shift ;;
      *) die "unknown option '$1'. Usage: ./dev run [--port N] [--store memory|postgres] [--no-build]" ;;
    esac
  done
  if [ -z "$store" ]; then
    if [ -n "${AEVOR__DATABASE:-}" ]; then store=postgres; else store=memory; fi
  fi
  case "$store" in
    memory) ;;
    postgres) [ -n "${AEVOR__DATABASE:-}" ] || die "--store postgres needs AEVOR__DATABASE (the connection string). Set it in .env (see .env.example) or the environment, then ./dev db apply." ;;
    *) die "--store is memory or postgres" ;;
  esac

  # shellcheck source=/dev/null
  source "$DEV_ROOT/tools/dev/build.sh"
  if [ "$build" -eq 1 ] || [ ! -f "$(server_dll)" ] || [ ! -d "$DEV_SITE" ]; then dev_build; fi

  trap 'stop_host' EXIT
  trap 'exit 130' INT
  trap 'exit 143' TERM

  local log="$DEV_OUT/run.log"
  if [ "$store" = "memory" ]; then
    say "no database configured: running the real host over its in-memory store (lost on exit)."
    start_host "real" "$port" "$log" -u AEVOR__DATABASE AEVOR__STORE=memory
  else
    start_host "real" "$port" "$log" AEVOR__STORE=
  fi

  if [ "$store" = "postgres" ] && ! curl -fsS -o /dev/null --max-time 5 "http://127.0.0.1:$port/health/ready"; then
    say "the host is up but not ready: PostgreSQL did not answer, or the schema is missing."
    say "start PostgreSQL and run ./dev db plan, then ./dev db apply."
  fi

  echo
  echo "Aevor Virtual is running (store: $store)."
  echo "  Local URL:  http://127.0.0.1:$port/"
  echo "  Page:       http://127.0.0.1:$port/src/kernel/index.html"
  echo "  Log:        $log"
  echo "  Stop:       Ctrl-C (the host is stopped with it)"
  wait "$HOST_PID" || true
}
