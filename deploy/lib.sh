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
