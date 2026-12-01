#!/usr/bin/env bash
# Restores a backup into the database named by PGDATABASE (AV-079).
#
#   deploy/restore.sh <backup.dump>
#
# The default target is a database with no aevor schema (a new, empty one):
# create it, restore, run the checks below, then point the server at it.
# Replacing a live database needs AEVOR_RESTORE_REPLACE=yes; a backup of the
# current contents is taken first. The server must be stopped for a replace.
#
# After the data is back: the sha256 sidecar is checked before anything is
# touched, migrate.sh brings an older backup up to the current schema (and
# refuses a backup whose files were edited), the application grants are
# re-applied, and deploy/sql/verify.sql proves every room's sequence allocator
# equals its last event. Participants return with their existing credentials.
#
# Settings: as for migrate.sh; AEVOR_BACKUP_* only when replacing.
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

backup="${1:-}"
[ -n "$backup" ] || die "usage: restore.sh <backup.dump>"
need_database
use_matching_pg_client
[ -f "$backup" ] || die "backup file not found"
[ -f "$backup.sha256" ] || die "the backup has no .sha256 sidecar; refusing to restore an unverified file"
[ "$(cut -d' ' -f1 < "$backup.sha256")" = "$(sha "$backup")" ] || die "the backup does not match its .sha256; it is damaged or altered"

if schema_present; then
  [ "${AEVOR_RESTORE_REPLACE:-}" = "yes" ] || die "the target database already holds aevor data; restore into an empty database, or set AEVOR_RESTORE_REPLACE=yes to replace it (a backup is taken first)"
  "$DEPLOY_DIR/backup.sh" pre-restore >/dev/null || die "the pre-restore backup failed; nothing was replaced"
  sql -c "DROP SCHEMA aevor CASCADE; DROP SCHEMA IF EXISTS aevor_deploy CASCADE"
fi

pg_restore --exit-on-error --single-transaction --no-owner --no-acl --dbname="$PGDATABASE" "$backup" \
  || die "pg_restore failed; the target database was left without the restored data"

"$DEPLOY_DIR/migrate.sh"
result=$(sql -f "$DEPLOY_DIR/sql/verify.sql")
[ "${result##*|}" = "0" ] || die "restored data is inconsistent ($result: rooms|events|inconsistent)"
say "restore verified ($result: rooms|events|inconsistent)"
