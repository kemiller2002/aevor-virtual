#!/usr/bin/env bash
# Brings a database to the schema declared in db/ (AV-079, AV-080, AV-158;
# DF-AEVOR-2026-0022). Strata 0.1.1 owns the schema; this script owns the
# review gate, the backup, and the few one-shot data steps Strata cannot express.
#
#   deploy/migrate.sh --check    read-only: print Strata's plan and the pending
#                                data steps. THIS SCRIPT'S codes: 0 current, 3 changes
#                                pending (not a Strata code), 1 blocked or unusable.
#   deploy/migrate.sh            apply. Order: backup (if the database holds
#                                data) -> prepare -> `strata apply` -> converged?
#                                -> data steps -> grants.
#
# Schema: Strata compares db/schema/** with the live database and applies the
# whole plan in ONE transaction: a failure rolls everything back and exits
# non-zero, so a failed run changes nothing and a rerun is the retry. A plan
# the gate marks "requires approval" is applied only when AEVOR_STRATA_APPROVE
# equals that plan's id, the value --check prints: a person reviewed exactly
# those findings. --allow-drops is never passed; a removal is a manual decision.
#
# Data steps: db/migrations/*.sql, each once, in name order, in one transaction
# together with its row in aevor_deploy.schema_migration (sha256 per file). They
# are for transforming existing rows (a backfill), which Strata does not do. A
# step already applied whose content changed is refused. They must be safe to
# retry. They are never schema changes: declare those under db/schema.
#
# Settings: PGHOST PGUSER PGDATABASE (+PGPASSWORD or PGPASSFILE); AEVOR_BACKUP_DIR
# (AEVOR_BACKUP_RETAIN_DAYS optional); AEVOR_STRATA_APPROVE; optional AEVOR_APP_ROLE
# (an existing login role that receives the application grants), AEVOR_DB_DIR.
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

check_only=0
[ "${1:-}" != "--check" ] || check_only=1
need_database
[ -f "$DB_DIR/strata.json" ] || die "no strata.json under the database directory"
require_strata

# One-shot data steps, by name.
steps() { [ ! -d "$DB_DIR/migrations" ] || (cd "$DB_DIR" && find migrations -maxdepth 1 -name '*.sql' | sort); }

ledger=$(sql -c "SELECT to_regclass('aevor_deploy.schema_migration') IS NOT NULL")
pending=()
while IFS= read -r file; do
  [ -n "$file" ] || continue
  actual=$(sha "$DB_DIR/$file")
  recorded=""
  if [ "$ledger" = "t" ]; then
    recorded=$(sql -v f="$file" <<<"SELECT sha256 FROM aevor_deploy.schema_migration WHERE file = :'f'")
  fi
  if [ -z "$recorded" ]; then
    pending+=("$file")
  elif [ "$recorded" != "$actual" ]; then
    die "$file changed after it was applied; add a new data step instead of editing it"
  fi
done < <(steps)

# The plan is read-only: Strata renders the declared side in a transaction it
# always rolls back, and reads the target's catalog.
plan_json=$(STRATA_PG="$(strata_connection)" strata plan --project "$DB_DIR" --json --brief 2>/dev/null) && plan_status=0 || plan_status=$?
# strata plan (v0.1.1): 0 allow or already matches; 1 block; 2 requires approval, but ALSO any failure to
# plan at all (it cannot connect, a file is unreadable). Only a JSON plan on stdout makes a 2 an approval.
if [ "$plan_status" -eq 2 ] && ! grep -q '"verdict":"requires-approval"' <<<"$plan_json"; then
  strata_run plan --project "$DB_DIR" >&2 || true; die "Strata could not plan (exit 2, no plan produced); nothing was changed"
fi
case "$plan_status" in 0|2) ;; 1) strata_run plan --project "$DB_DIR" >&2 || true; die "Strata blocks this plan; nothing was changed. Fix the declared schema or the data first" ;;
  *) strata_run plan --project "$DB_DIR" >&2 || true; die "Strata could not plan (exit $plan_status); nothing was changed" ;; esac
changes=$(sed -n 's/.*"changeCount":\([0-9]*\).*/\1/p' <<<"$plan_json" | head -1)
[ -n "$changes" ] || die "Strata's plan could not be read"
plan_id=$(sha256sum <<<"$plan_json" | cut -d' ' -f1)

say "Strata plan: $changes change(s), $plan_id (plan id), ${#pending[@]} data step(s) pending"
if [ "$changes" -gt 0 ] || [ "$check_only" -eq 1 ]; then
  strata_run plan --project "$DB_DIR" >&2 || true
fi

if [ "$changes" -eq 0 ] && [ "${#pending[@]}" -eq 0 ]; then
  say "schema is current; nothing to apply"
elif [ "$check_only" -eq 1 ]; then
  [ "$plan_status" -ne 2 ] || say "the plan needs approval: review it, then set AEVOR_STRATA_APPROVE=$plan_id"
  exit 3
else
  if [ "$plan_status" -eq 2 ] && [ "$changes" -gt 0 ] && [ "${AEVOR_STRATA_APPROVE:-}" != "$plan_id" ]; then
    die "Strata's gate requires approval of this plan (id $plan_id). Review it above, then re-run with AEVOR_STRATA_APPROVE=$plan_id. Nothing was changed"
  fi
  if schema_present; then
    say "taking a backup before the migration"
    "$DEPLOY_DIR/backup.sh" pre-migrate >/dev/null || die "the pre-migration backup failed; nothing was migrated"
  fi
  sql -f "$DEPLOY_DIR/sql/prepare.sql"
  if [ "$changes" -gt 0 ]; then
    approve=(); [ "$plan_status" -ne 2 ] || approve=(--approve)
    log=$(mktemp); trap 'rm -f "$log"' EXIT
    if STRATA_PG="$(strata_connection)" strata apply --project "$DB_DIR" --confirm "${approve[@]}" >"$log" 2>&1; then
      redact < "$log" | grep -E '^Applied|^APPROVED|^  creates|^  adds' >&2 || true
    else
      redact < "$log" | grep -E -A6 'FAILED|REFUSED|ROLLED BACK|error:' >&2 || redact < "$log" | tail -10 >&2
      die "Strata apply failed and rolled back; the database is unchanged. Fix the cause and re-run this command (it is the retry); to return to a backup instead: deploy/restore.sh"
    fi
    after=$(STRATA_PG="$(strata_connection)" strata plan --project "$DB_DIR" --json --brief 2>/dev/null | sed -n 's/.*"changeCount":\([0-9]*\).*/\1/p' | head -1)
    [ "${after:-x}" = "0" ] || die "after applying, Strata still proposes ${after:-an unreadable number of} change(s); the database does not match db/. Run: deploy/migrate.sh --check"
    say "applied; a second plan proposes 0 changes"
  fi
  for file in "${pending[@]}"; do
    sql -v f="$file" -v p="$DB_DIR/$file" -v h="$(sha "$DB_DIR/$file")" <<'SQL'
BEGIN;
SELECT pg_advisory_xact_lock(7907062) AS locked \gset
SELECT EXISTS (SELECT 1 FROM aevor_deploy.schema_migration WHERE file = :'f') AS done \gset
\if :done
\else
\i :p
INSERT INTO aevor_deploy.schema_migration (file, sha256) VALUES (:'f', :'h');
\endif
COMMIT;
SQL
    say "applied data step $file"
  done
fi

if [ -n "${AEVOR_APP_ROLE:-}" ] && [ "$check_only" -eq 0 ]; then
  sql -v app_role="$AEVOR_APP_ROLE" -f "$DEPLOY_DIR/sql/grants.sql" || die "granting to AEVOR_APP_ROLE failed; the role must already exist"
fi
