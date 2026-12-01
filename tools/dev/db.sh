#!/usr/bin/env bash
# Local database commands: `./dev db <command>` (DF-AEVOR-2026-0022).
#
#   status            the target (never its password), Strata's identity, reachability
#   create            create the local database if it does not exist
#   plan              Strata's plan against the target, read-only; prints the plan id
#   apply [--approve <plan id>]
#                     bring the target to the schema declared in db/: backup when it
#                     holds data, `strata apply`, a second plan that must be empty,
#                     then the data steps. Safe on a fresh database and on one with
#                     saved rooms; the second run proposes nothing.
#   verify            exit 0 only when Strata proposes 0 changes and every room's
#                     sequence allocator equals its last event
#   recover [--from <backup.dump>]
#                     after a failed apply: show the state (a failed apply changed
#                     nothing). --from replaces the target with a backup.
#
# One code path with deployment: this wraps deploy/migrate.sh, adding only the
# scope. The target is the local development database (AEVOR_DEV_DB, default
# aevor_dev) or a disposable one (aevor_rehearsal_*, aevor_e2e_*), on this
# machine; any other host or database name is refused. Credentials come from
# libpq (PGUSER, PGPASSWORD or PGPASSFILE), never from the command line, and are
# never printed. The ordinary build and the mocked UI need none of this.
set -euo pipefail
DEV_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_DIR="$(cd "$DEV_DIR/../.." && pwd)"
DEPLOY_DIR="$REPO_DIR/deploy"
# shellcheck source=../../deploy/lib.sh
source "$DEPLOY_DIR/lib.sh"

export PGHOST="${PGHOST:-localhost}" PGPORT="${PGPORT:-5432}"
export PGDATABASE="${AEVOR_DEV_DB:-${PGDATABASE:-aevor_dev}}"
case "$PGHOST" in localhost|127.0.0.1|::1|/*) ;; *) die "the local database commands only target this machine; PGHOST is not local" ;; esac
[[ "$PGDATABASE" =~ ^(aevor_dev|aevor_(rehearsal|e2e)_[a-z0-9_]+)$ ]] \
  || die "the local database commands only target aevor_dev or a disposable aevor_rehearsal_*/aevor_e2e_* database (got '$PGDATABASE'); to deploy anywhere else use deploy/migrate.sh"
[ -n "${PGUSER:-}" ] || export PGUSER="$(id -un)"
export AEVOR_BACKUP_DIR="${AEVOR_BACKUP_DIR:-$REPO_DIR/.dev/backups}" AEVOR_BACKUP_RETAIN_DAYS="${AEVOR_BACKUP_RETAIN_DAYS:-14}"

db_exists() { [ "$(PGDATABASE=postgres sql -c "SELECT count(*) FROM pg_database WHERE datname = '$PGDATABASE'")" = 1 ]; }
target() { echo "target: $PGUSER@$PGHOST:$PGPORT/$PGDATABASE (password from $([ -n "${PGPASSWORD:-}" ] && echo PGPASSWORD || echo PGPASSFILE/libpq), not shown)"; }
need_target() { db_exists || die "database $PGDATABASE does not exist; run: ./dev db create"; }

cmd="${1:-}"; [ "$#" -eq 0 ] || shift
case "$cmd" in
  status)
    target
    strata verify --root "$REPO_DIR" >/dev/null 2>&1 && echo "strata: $(strata version | sed -n 's/.*"releaseVersion": "\([^"]*\)".*/\1/p') (matches .echelon/strata.json)" || echo "strata: missing or not the pinned release"
    if db_exists; then echo "database: exists, $(PGDATABASE=$PGDATABASE sql -c "SELECT CASE WHEN to_regclass('aevor.room') IS NULL THEN 'no aevor schema' ELSE (SELECT count(*) FROM aevor.room) || ' room(s)' END")"; else echo "database: does not exist"; fi ;;
  create)
    target
    if db_exists; then echo "database $PGDATABASE already exists"; else PGDATABASE=postgres sql -c "CREATE DATABASE \"$PGDATABASE\""; echo "created $PGDATABASE"; fi ;;
  plan)
    target; need_target; require_strata
    exec "$DEPLOY_DIR/migrate.sh" --check ;;
  apply)
    target; need_target; require_strata
    if [ "${1:-}" = "--approve" ]; then [ -n "${2:-}" ] || die "usage: ./dev db apply --approve <plan id>"; export AEVOR_STRATA_APPROVE="$2"; fi
    "$DEPLOY_DIR/migrate.sh"
    echo "ok: $PGDATABASE matches db/ (a second ./dev db plan proposes 0 changes)" ;;
  verify)
    target; need_target; require_strata
    "$DEPLOY_DIR/migrate.sh" --check >/dev/null 2>&1 || { "$DEPLOY_DIR/migrate.sh" --check 2>&1 | tail -20; die "verify failed: the database does not match db/"; }
    result=$(sql -f "$DEPLOY_DIR/sql/verify.sql")
    [ "${result##*|}" = "0" ] || die "verify failed: $result (rooms|events|inconsistent)"
    echo "verified: 0 changes proposed; $result (rooms|events|inconsistent)" ;;
  recover)
    target
    if [ "${1:-}" = "--from" ]; then
      dump="${2:-}"; [ -f "$dump" ] || die "usage: ./dev db recover --from <backup.dump>"
      [ "$PGDATABASE" != "aevor_dev" ] || [ "${AEVOR_CONFIRM_REPLACE:-}" = "$PGDATABASE" ] || die "this replaces $PGDATABASE with the backup; confirm with AEVOR_CONFIRM_REPLACE=$PGDATABASE"
      PGDATABASE=postgres sql -c "DROP DATABASE IF EXISTS \"$PGDATABASE\" WITH (FORCE)" -c "CREATE DATABASE \"$PGDATABASE\""
      "$DEPLOY_DIR/restore.sh" "$dump"
    else
      need_target
      echo "A failed apply is one rolled-back transaction: the schema is as it was. State now:"
      "$DEPLOY_DIR/migrate.sh" --check 2>&1 | tail -25 || true
      echo "backups in $AEVOR_BACKUP_DIR:"; ls -1t "$AEVOR_BACKUP_DIR" 2>/dev/null | grep '\.dump$' | head -5 || true
      echo "Retry: fix the cause, then ./dev db apply.  Return to a backup: ./dev db recover --from <file>"
    fi ;;
  *) sed -n '2,/^set -euo/p' "${BASH_SOURCE[0]}" | sed '$d; s/^# \{0,1\}//'; [ -z "$cmd" ] || exit 2 ;;
esac
