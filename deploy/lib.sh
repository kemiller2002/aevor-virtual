#!/usr/bin/env bash
# Shared helpers for the deploy scripts (AV-079, WI-0062). Source it; do not run it.
# Nothing here prints the value of a setting: a connection string or password
# in a terminal or CI log is a leak.
set -euo pipefail

DEPLOY_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$DEPLOY_DIR/.." && pwd)"

die() { echo "deploy: $*" >&2; exit 1; }
say() { echo "deploy: $*" >&2; }

# Names every unset or blank setting in one message, never a value.
need() {
  local missing=() name
  for name in "$@"; do
    [ -n "${!name:-}" ] || missing+=("$name")
  done
  [ "${#missing[@]}" -eq 0 ] || die "missing required setting(s): ${missing[*]}"
}

# The database is addressed through libpq's own environment (PGHOST, PGPORT,
# PGUSER, PGDATABASE, and PGPASSWORD or PGPASSFILE), so no credential appears
# in an argument list or the process table.
need_database() { need PGHOST PGUSER PGDATABASE; }

sql() { psql -X -q -At -v ON_ERROR_STOP=1 "$@"; }

sha() { sha256sum "$1" | cut -d' ' -f1; }

DB_DIR="${AEVOR_DB_DIR:-$REPO_DIR/db}"

schema_present() { [ "$(sql -c "SELECT to_regclass('aevor.room') IS NOT NULL")" = "t" ]; }

# pg_dump and pg_restore must be the server's major version: a newer client
# writes statements an older server rejects (seen in CI: "transaction_timeout").
# Prefer the matching Debian/Ubuntu client when several are installed, and
# refuse a mismatch rather than produce a backup that cannot be restored.
use_matching_pg_client() {
  local major bin
  major="$(sql -c "SHOW server_version_num")"; major="${major%????}"
  bin="/usr/lib/postgresql/$major/bin"
  [ ! -x "$bin/pg_dump" ] || PATH="$bin:$PATH"
  local client; client="$(pg_dump --version | sed -n 's/^pg_dump (PostgreSQL) \([0-9]*\).*/\1/p')"
  [ "$client" = "$major" ] || die "pg_dump is version $client but the server is version $major; install the matching PostgreSQL client"
}

# ---- Strata (DF-AEVOR-2026-0022) -------------------------------------------
# Strata 0.1.1 is the only tool that changes the schema declared under db/.
# It reads the target through STRATA_PG, an Npgsql connection string built here
# from the same libpq variables as everything else and exported only to the
# strata process; it is never printed, and strata_run redacts a password
# should one appear in any output.

# Where Strata's own identity file lives: next to db/, in a checkout and in a
# deployment bundle alike (AEVOR_STRATA_ROOT overrides).
strata_root() {
  if [ -n "${AEVOR_STRATA_ROOT:-}" ]; then echo "$AEVOR_STRATA_ROOT"
  elif [ -f "$(dirname "$DB_DIR")/.echelon/strata.json" ]; then dirname "$DB_DIR"
  else echo "$REPO_DIR"; fi
}

# The executable must be exactly the release the repository pins
# (.echelon/strata.json, from conditor.json); `strata verify` checks that.
require_strata() {
  command -v strata >/dev/null || die "strata is not installed; install the pinned release with Conditor (docs/operations/database.md)"
  local status=0
  strata verify --root "$(strata_root)" >/dev/null 2>&1 || status=$?
  # strata verify (Lifecycle.fs, v0.1.1): 0 healthy, 2 invalid invocation, 3 the release is not the pinned one.
  case "$status" in
    0) ;;
    3) die "the installed strata is not the release this repository pins (.echelon/strata.json); run: strata verify --root $(strata_root)" ;;
    *) die "strata verify could not run (exit $status); run: strata verify --root $(strata_root)" ;;
  esac
}

strata_connection() {
  local port="${PGPORT:-5432}" ssl="" cs
  case "${PGSSLMODE:-}" in
    require) ssl=";SSL Mode=Require" ;; verify-ca|verify-full) ssl=";SSL Mode=VerifyFull" ;; disable) ssl=";SSL Mode=Disable" ;;
  esac
  cs="Host=$PGHOST;Port=$port;Username=$PGUSER;Database=$PGDATABASE$ssl"
  # Without PGPASSWORD, Npgsql reads PGPASSFILE / ~/.pgpass itself.
  [ -z "${PGPASSWORD:-}" ] || cs="$cs;Password=$PGPASSWORD"
  printf '%s' "$cs"
}

redact() {
  if [ -n "${PGPASSWORD:-}" ]; then sed "s/$(printf '%s' "$PGPASSWORD" | sed 's/[][\.*^$/]/\\&/g')/[redacted]/g"; else cat; fi
}

# strata_run <args...>: runs strata against the target; stdout and stderr both
# go to stdout, redacted. Strata's "no SQL corpus" notice is dropped: this tool
# never proposes a removal (no --allow-drops), so it does not apply.
strata_run() {
  STRATA_PG="$(strata_connection)" strata "$@" 2>&1 | redact | grep -v -E '^warning: no SQL corpus|^ +Removals cannot be cleared|^ +"no dependency found" is not evidence'
  return "${PIPESTATUS[0]}"
}

# The identity of a plan: the sha256 of Strata's own JSON for it. An approval
# names this value, so it covers exactly the findings a person reviewed.
strata_plan_id() {
  STRATA_PG="$(strata_connection)" strata plan --project "$DB_DIR" --json --brief 2>/dev/null | sha256sum | cut -d' ' -f1 || true
}
