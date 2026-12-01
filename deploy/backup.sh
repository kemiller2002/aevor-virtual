#!/usr/bin/env bash
# Backs up the database's aevor schemas and expires old backups (AV-079).
#
#   deploy/backup.sh [label]      prints the path of the new backup on stdout
#
# The backup is a pg_dump custom-format file with a sha256 sidecar. It holds
# every room in full, including credential hashes: protect it like the
# database.
#
# These are the backups this repository takes itself: before a migration or a
# restore, and by hand. The hosting platform's own backup policy governs how
# long the database is retained and whether copies are kept off the server
# (OWNER-2026-12-01-01); this script only keeps its own directory from growing:
# it deletes dump files here older than AEVOR_BACKUP_RETAIN_DAYS (optional,
# default 14). Deleting a room does not reach backups already taken.
#
# Settings: PGHOST PGUSER PGDATABASE (+PGPASSWORD or PGPASSFILE),
# AEVOR_BACKUP_DIR, and optionally AEVOR_BACKUP_RETAIN_DAYS (a whole number of
# days, 1 or more; default 14).
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

need_database
use_matching_pg_client
need AEVOR_BACKUP_DIR
AEVOR_BACKUP_RETAIN_DAYS="${AEVOR_BACKUP_RETAIN_DAYS:-14}"
[[ "$AEVOR_BACKUP_RETAIN_DAYS" =~ ^[1-9][0-9]*$ ]] || die "AEVOR_BACKUP_RETAIN_DAYS must be a whole number of days, 1 or more"
label="${1:-manual}"
[[ "$label" =~ ^[a-z0-9-]+$ ]] || die "the backup label may hold only lowercase letters, digits and hyphens"

umask 077
mkdir -p "$AEVOR_BACKUP_DIR"
file="$AEVOR_BACKUP_DIR/aevor-$(date -u +%Y%m%dT%H%M%SZ)-$$-$label.dump"

pg_dump --format=custom --no-owner --no-acl --schema=aevor --schema=aevor_deploy --file="$file" \
  || { rm -f "$file"; die "pg_dump failed"; }
pg_restore --list "$file" >/dev/null || { rm -f "$file"; die "the new backup cannot be read back"; }
echo "$(sha "$file")  $(basename "$file")" > "$file.sha256"

find "$AEVOR_BACKUP_DIR" -maxdepth 1 -name 'aevor-*.dump' -mtime +"$AEVOR_BACKUP_RETAIN_DAYS" -print0 |
  while IFS= read -r -d '' old; do rm -f -- "$old" "$old.sha256"; done

say "backup written ($label); retention $AEVOR_BACKUP_RETAIN_DAYS day(s)"
echo "$file"
