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
