#!/usr/bin/env bash
# Applies pending schema files, once each and in order (AV-079, AV-080).
#
#   deploy/migrate.sh [--check]
#
# Order: the Strata baseline in db/strata.json (room table, tables, indexes,
# routines, triggers), then db/migrations/*.sql by name. Each file runs in its
# own transaction together with its row in aevor_deploy.schema_migration, so a
# failed file changes nothing and a repeat run applies nothing twice.
#
# A file already applied whose content has since changed is refused: editing
# an applied file would silently diverge deployed databases from the repository.
# Add a db/migrations file instead.
#
# Before applying anything to a database that already holds data, a backup is
# taken (deploy/backup.sh) and a failed backup stops the migration.
#
# Settings: PGHOST PGUSER PGDATABASE (+PGPASSWORD or PGPASSFILE); for the
# backup AEVOR_BACKUP_DIR (AEVOR_BACKUP_RETAIN_DAYS is optional); optional AEVOR_APP_ROLE
# (an existing login role that receives the application grants), AEVOR_DB_DIR.
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

check_only=0
[ "${1:-}" != "--check" ] || check_only=1
need_database
[ -f "$DB_DIR/strata.json" ] || die "no strata.json under the database directory"

# Baseline files in dependency order, relative to the database directory.
files() {
  sed -n 's/^ *"\(schema\/[^"]*\.sql\)".*/\1/p' "$DB_DIR/strata.json" |
    awk '{ r = 4
           if ($0 ~ /\/tables\/room\.sql$/) r = 0
           else if ($0 ~ /\/tables\//) r = 1
           else if ($0 ~ /\/indexes\//) r = 2
           else if ($0 ~ /\/routines\//) r = 3
           print r " " $0 }' | sort -k1,1n -k2,2 | cut -d' ' -f2
  if [ -d "$DB_DIR/migrations" ]; then
    (cd "$DB_DIR" && find migrations -maxdepth 1 -name '*.sql' | sort)
  fi
}

ledger=$(sql -c "SELECT to_regclass('aevor_deploy.schema_migration') IS NOT NULL")
if [ "$ledger" != "t" ] && schema_present; then
  die "the aevor schema exists but has no migration ledger; it was not created by this tool. Restore a backup of this tool's own database, or start from an empty database"
fi

pending=()
while IFS= read -r file; do
  [ -f "$DB_DIR/$file" ] || die "listed schema file is missing: $file"
  actual=$(sha "$DB_DIR/$file")
  recorded=""
  if [ "$ledger" = "t" ]; then
    recorded=$(sql -v f="$file" <<<"SELECT sha256 FROM aevor_deploy.schema_migration WHERE file = :'f'")
  fi
  if [ -z "$recorded" ]; then
    pending+=("$file")
  elif [ "$recorded" != "$actual" ]; then
    die "$file changed after it was applied; add a migration under db/migrations instead of editing it"
  fi
done < <(files)

if [ "${#pending[@]}" -eq 0 ]; then
  say "schema is current; nothing to apply"
else
  say "${#pending[@]} schema file(s) pending"
  [ "$check_only" -eq 0 ] || exit 3
  if schema_present; then
    say "taking a backup before the migration"
    "$DEPLOY_DIR/backup.sh" pre-migrate >/dev/null || die "the pre-migration backup failed; nothing was migrated"
  fi
  sql -f "$DEPLOY_DIR/sql/prepare.sql"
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
    say "applied $file"
  done
fi

if [ -n "${AEVOR_APP_ROLE:-}" ]; then
  sql -v app_role="$AEVOR_APP_ROLE" -f "$DEPLOY_DIR/sql/grants.sql" || die "granting to AEVOR_APP_ROLE failed; the role must already exist"
fi
