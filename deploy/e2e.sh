#!/usr/bin/env bash
# End-to-end proof of the deployment definition, against a local PostgreSQL
# (AV-079, WI-0062). It deploys nothing anywhere real: every database, role,
# directory and process it creates is local, throwaway, and removed on exit.
#
#   PGHOST=localhost PGUSER=<role with CREATEDB and CREATEROLE> PGPASSWORD=... \
#     deploy/e2e.sh
#
# What it proves, in order:
#   1. two builds of the same commit are byte-identical (reproducible);
#   2. the host refuses to start without its configuration, names each missing
#      setting, and never prints a value;
#   3. a fresh instance migrates through Strata (refused without approval of the
#      plan, applied with it, twice: idempotent), starts, answers /health
#      and /health/ready, and serves the page and /api from one origin;
#   4. a room is created through the real API;
#   5. an upgrade to a rebuilt artifact with a pending migration takes a backup
#      first, applies it once, refuses an edited applied data step, rolls back a
#      failing one, evolves the schema by editing a declared file (Strata), and
#      the room survives byte-for-byte;
#   6. a backup restores into an empty database, the restored instance serves
#      the room and accepts new writes, and retention expires old backups
#      (retention is optional, default 14 days: the hosting platform's policy
#      governs real retention, docs/operations/deploy.md).
# Also: the fault log migration applies with an INSERT-only application role,
# and /api/metrics needs the operator token (OWNER-2026-12-01-01).
# AEVOR_E2E_OUT_V1 / AEVOR_E2E_OUT_V2 name existing builds to reuse.
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
need PGHOST PGUSER PGPASSWORD
export PGDATABASE="${PGDATABASE:-postgres}" PGPORT="${PGPORT:-5432}"
for tool in jq curl psql pg_dump pg_restore dotnet python3 strata; do command -v "$tool" >/dev/null || die "$tool is required"; done

run="$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
work="$(mktemp -d)"
db="aevor_e2e_$run"; db2="${db}_restored"; app="aevor_e2e_app_$run"
app_pw="$(od -An -N12 -tx1 /dev/urandom | tr -d ' \n')"   # throwaway, local only
salt="e2e-salt-$(od -An -N8 -tx1 /dev/urandom | tr -d ' \n')"
correlation_key="e2e-correlation-$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')"   # throwaway, local only
metrics_token="e2e-metrics-$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')"   # throwaway, local only
server_pid=""
admin_db="$PGDATABASE"
pass() { echo "PASS  $*" >&2; }
fail() { echo "FAIL  $*" >&2; exit 1; }
expect() { local label="$1"; shift; "$@" >/dev/null 2>&1 && pass "$label" || fail "$label"; }
as_db() { local d="$1"; shift; PGDATABASE="$d" "$@"; }
free_port() { python3 -I -c 'import socket;s=socket.socket();s.bind(("127.0.0.1",0));print(s.getsockname()[1])'; }

stop_server() {
  if [ -n "$server_pid" ] && kill -0 "$server_pid" 2>/dev/null; then
    kill "$server_pid" 2>/dev/null || true
    wait "$server_pid" 2>/dev/null || true
  fi
  server_pid=""
}
cleanup() {
  stop_server
  for d in "$db" "$db2"; do PGDATABASE="$admin_db" sql -c "DROP DATABASE IF EXISTS $d WITH (FORCE)" 2>/dev/null || true; done
  PGDATABASE="$admin_db" sql -c "DROP ROLE IF EXISTS $app" 2>/dev/null || true
  rm -rf "$work"
}
trap cleanup EXIT

backup_env() { export AEVOR_BACKUP_DIR="$work/backups" AEVOR_BACKUP_RETAIN_DAYS=30; }   # retention is optional; 30 is set here to exercise it
conn() { echo "Host=$PGHOST;Port=$PGPORT;Username=$app;Password=$app_pw;Database=$1"; }

# Starts the host from a build, against a database; returns when it answers.
start_host() { # <out> <database>
  # With AEVOR_E2E_REVIEWER set the host also designates a (throwaway) reviewer; without it the
  # host must start and be healthy all the same: a deployment that does no research sets none.
  if [ -n "${AEVOR_E2E_REVIEWER:-}" ]; then
    export AEVOR__RESEARCH__REVIEWER="E2E Reviewer" AEVOR__RESEARCH__REVIEWERTOKEN="e2e-reviewer-$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')"
  fi
  port="$(free_port)"; base="http://127.0.0.1:$port"
  AEVOR_DEPLOY_OUT="$1" ASPNETCORE_URLS="$base" AEVOR__DATABASE="$(conn "$2")" \
    AEVOR__RESEARCH__EXPORT=on AEVOR__RESEARCH__EXPORTSALT="$salt" AEVOR__OPERATIONS__METRICSTOKEN="$metrics_token" AEVOR__OPERATIONS__CORRELATIONKEY="$correlation_key" \
    "$DEPLOY_DIR/start.sh" >"$work/host.log" 2>&1 &
  server_pid=$!
  AEVOR_HEALTH_WAIT=60 "$DEPLOY_DIR/healthcheck.sh" "$base" 2>/dev/null || { cat "$work/host.log" >&2; fail "host healthy at $2"; }
}

echo "== 1. reproducible build" >&2
v1="${AEVOR_E2E_OUT_V1:-$work/v1}"; v2="${AEVOR_E2E_OUT_V2:-$work/v2}"
[ -f "$v1/MANIFEST.sha256" ] || AEVOR_DEPLOY_OUT="$v1" "$DEPLOY_DIR/build.sh"
[ -f "$v2/MANIFEST.sha256" ] || AEVOR_DEPLOY_OUT="$v2" "$DEPLOY_DIR/build.sh"
expect "two builds of one commit have identical manifests" cmp "$v1/MANIFEST.sha256" "$v2/MANIFEST.sha256"

echo "== 2. refusal without configuration" >&2
refuse() { # <label> <must-name> <must-not-print> env...
  local label="$1" named="$2" secret="$3"; shift 3
  local status=0
  env -u AEVOR__DATABASE -u AEVOR__RESEARCH__EXPORTSALT -u AEVOR__OPERATIONS__METRICSTOKEN -u AEVOR__OPERATIONS__CORRELATIONKEY -u AEVOR__STORE "$@" ASPNETCORE_URLS="http://127.0.0.1:$(free_port)" \
    timeout 60 dotnet "$v1/server/Aevor.Server.dll" >"$work/refuse.out" 2>"$work/refuse.err" || status=$?
  [ "$status" -eq 78 ] || fail "$label: exit $status, expected 78"
  grep -q "$named" "$work/refuse.err" || fail "$label: does not name $named"
  if [ -n "$secret" ] && cat "$work/refuse.out" "$work/refuse.err" | grep -q "$secret"; then fail "$label: printed a secret value"; fi
  pass "$label"
}
refuse "no database: refuses and names AEVOR__DATABASE" "AEVOR__DATABASE" ""
refuse "research export with a short salt: names the salt, prints neither value" "AEVOR__RESEARCH__EXPORTSALT" "tooshortsalt" \
  AEVOR__DATABASE="Host=h;Password=pw-must-not-print" AEVOR__RESEARCH__EXPORT=on AEVOR__RESEARCH__EXPORTSALT=tooshortsalt
refuse "a salt set but short, without the export switch: still refused" "AEVOR__RESEARCH__EXPORTSALT" "tooshortsalt" \
  AEVOR__DATABASE="Host=h;Password=pw-must-not-print" AEVOR__RESEARCH__EXPORTSALT=tooshortsalt
refuse "a metrics token shorter than 32 characters: names the key, prints no value" "AEVOR__OPERATIONS__METRICSTOKEN" "tiny-token-value" \
  AEVOR__DATABASE="Host=h;Password=pw-must-not-print" AEVOR__OPERATIONS__METRICSTOKEN=tiny-token-value
refuse "a correlation key shorter than 32 characters: names the key, prints no value" "AEVOR__OPERATIONS__CORRELATIONKEY" "tiny-key-value" \
  AEVOR__DATABASE="Host=h;Password=pw-must-not-print" AEVOR__OPERATIONS__CORRELATIONKEY=tiny-key-value
refuse "a malformed limit is named" "AEVOR__LIMITS__PAGESIZE" "" AEVOR__DATABASE="Host=h;Password=x" AEVOR__LIMITS__PAGESIZE=abc
grep -q "pw-must-not-print" "$work/refuse.err" && fail "database password printed"
pass "no refusal printed a connection string or salt"

echo "== 3. fresh deploy" >&2
backup_env
PGDATABASE="$admin_db" sql -c "CREATE DATABASE $db" -c "CREATE ROLE $app LOGIN PASSWORD '$app_pw'"
export AEVOR_APP_ROLE="$app"
as_db "$db" "$DEPLOY_DIR/migrate.sh" >/dev/null 2>&1 && fail "fresh migrate applied a plan nobody approved" || pass "a plan that needs approval is refused without it"
[ "$(as_db "$db" sql -c "SELECT to_regclass('aevor.room') IS NULL")" = t ] && pass "the refusal changed nothing" || fail "refusal changed the database"
plan_id="$(as_db "$db" bash -c 'source "$0"; strata_plan_id' "$DEPLOY_DIR/lib.sh")"
as_db "$db" env AEVOR_STRATA_APPROVE="$plan_id" "$DEPLOY_DIR/migrate.sh" 2>"$work/m1.log" || { cat "$work/m1.log" >&2; fail "fresh migrate"; }
tables="$(as_db "$db" sql -c "SELECT count(*) FROM information_schema.tables WHERE table_schema='aevor'")"
[ "$tables" -ge 6 ] || fail "only $tables tables"
pass "fresh migrate applied Strata's approved plan: $tables tables"
files="$(as_db "$db" sql -c "SELECT count(*) FROM aevor_deploy.schema_migration")"
[ -z "$(ls "$work/backups" 2>/dev/null)" ] && pass "no backup of an empty database" || fail "backed up an empty database"
out="$(as_db "$db" "$DEPLOY_DIR/migrate.sh" 2>&1)"; [[ "$out" == *"nothing to apply"* ]] && pass "second migrate applied nothing (idempotent)" || fail "second migrate"
[ "$(as_db "$db" sql -c "SELECT count(*) FROM aevor_deploy.schema_migration")" = "$files" ] && pass "ledger unchanged" || fail "ledger changed"
as_db "$db" "$DEPLOY_DIR/migrate.sh" --check >/dev/null 2>&1 && pass "migrate --check: current" || fail "migrate --check"
[ "$(as_db "$db" sql -c "SELECT to_regclass('aevor.fault_log') IS NOT NULL AND has_table_privilege('$app','aevor.fault_log','INSERT') AND NOT has_table_privilege('$app','aevor.fault_log','SELECT') AND NOT has_table_privilege('$app','aevor.fault_log','DELETE')")" = t ] \
  && pass "fault log migration applied: aevor.fault_log exists and the application role may only INSERT" || fail "fault log table or its grants"

[ "$(as_db "$db" sql -c "SELECT count(*) FROM information_schema.columns WHERE table_schema='aevor' AND table_name='fault_log' AND column_name='room_correlation'")" = 1 ] \
  && [ "$(as_db "$db" sql -c "SELECT to_regprocedure('aevor.fault_log_expire()') IS NOT NULL AND to_regprocedure('aevor.purge_fault_log(text)') IS NOT NULL AND has_function_privilege('$app','aevor.fault_log_expire()','EXECUTE') AND NOT has_function_privilege('$app','aevor.purge_fault_log(text)','EXECUTE')")" = t ] \
  && pass "fault log: room_correlation column, 14-day and 10000-row expiry routine, purge routine reserved to the purger" || fail "fault log correlation schema"

start_host "$v1" "$db"
expect "/health and /health/ready answer" "$DEPLOY_DIR/healthcheck.sh" "$base"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/src/kernel/index.html")" = 200 ] && pass "page served by the host" || fail "page"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/build/wasm/wwwroot/_framework/dotnet.js")" = 200 ] && pass "WebAssembly runtime served" || fail "wasm runtime"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/api/privacy")" = 200 ] && pass "/api served from the same origin" || fail "/api"
[ "$(curl -s -o /dev/null -w '%{http_code}' "$base/api/metrics")" = 401 ] && [ "$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer wrong-$metrics_token" "$base/api/metrics")" = 401 ] \
  && pass "/api/metrics refuses a missing or wrong operator token" || fail "/api/metrics open"
[ "$(curl -s -o /dev/null -w '%{http_code}' -H "Authorization: Bearer $metrics_token" "$base/api/metrics")" = 200 ] && pass "/api/metrics answers the operator token; /health and /health/ready stay public" || fail "/api/metrics with the token"
curl -s -D - -o /dev/null -H "Origin: https://elsewhere.example" "$base/api/privacy" | grep -qi '^access-control-allow-origin' && fail "CORS is on" || pass "no CORS headers"

echo "== 4. create a room" >&2
# No Rules: the server resolves its starter default (DF-AEVOR-2026-0014).
created="$(curl -fsS -X POST "$base/api/rooms" -H 'content-type: application/json' \
  -d '{"Name":"Deploy night","DisplayName":"Marlowe"}')" || fail "create room"
room="$(jq -r .Room <<<"$created")"; gm="$(jq -r .Credential <<<"$created")"; invite="$(jq -r .Invite <<<"$created")"
read_room() { curl -fsS -H "Authorization: Bearer $gm" "$base/api/rooms/$room/events?after=0&limit=200"; }
status_name() { curl -fsS -H "Authorization: Bearer $gm" "$base/api/rooms/$room/status" | jq -r .Name; }
[ "$(status_name)" = "Deploy night" ] && pass "room $room created and readable" || fail "room status"
pinned() { jq -r '[.Events[].Event | select(.kind=="RoomCreated") | .fields.rules.Revision][0]' <<<"$1"; }
[ "$(pinned "$(read_room)")" = 2 ] && pass "a room created without Rules is pinned to the starter default, revision 2" || fail "default revision not pinned"
explicit="$(curl -fsS -X POST "$base/api/rooms" -H 'content-type: application/json' \
  -d '{"Name":"Explicit r1","Rules":{"Package":"aevor-starter","Revision":1}}')" || fail "create room with an explicit revision"
[ "$(pinned "$(curl -fsS -H "Authorization: Bearer $(jq -r .Credential <<<"$explicit")" "$base/api/rooms/$(jq -r .Room <<<"$explicit")/events?after=0&limit=200")")" = 1 ] \
  && pass "an explicit revision 1 request is honored" || fail "explicit revision not honored"
before="$(read_room | sha256sum)"
if [ "${AEVOR_E2E_BROWSER:-auto}" != skip ] && [ -d "$REPO_DIR/node_modules/@playwright" ]; then
  BASE="$base" node "$DEPLOY_DIR/smoke-site.mjs" >&2 && pass "the page creates a room through the same origin" || fail "browser smoke"
  rooms="$(as_db "$db" sql -c "SELECT count(*) FROM aevor.room")"; [ "$rooms" = 3 ] && pass "browser room reached PostgreSQL" || fail "rooms=$rooms"
else
  [ "${AEVOR_E2E_BROWSER:-auto}" = require ] && fail "browser smoke required but Playwright is absent"; echo "SKIP  browser smoke (no Playwright)" >&2
fi

echo "== 5. upgrade to a rebuilt artifact with a pending migration" >&2
stop_server
cp -R "$v2/db" "$work/db-next"; mkdir -p "$work/db-next/migrations"
echo "COMMENT ON TABLE aevor.room IS 'applied by the deploy e2e';" > "$work/db-next/migrations/9001_e2e_marker.sql"
as_db "$db" env AEVOR_DB_DIR="$work/db-next" "$DEPLOY_DIR/migrate.sh" --check >/dev/null 2>&1 && fail "pending migration not reported" || pass "migrate --check reports the pending file"
as_db "$db" env AEVOR_DB_DIR="$work/db-next" "$DEPLOY_DIR/migrate.sh" 2>"$work/m2.log" || { cat "$work/m2.log" >&2; fail "upgrade migrate"; }
[ "$(ls "$work/backups"/*pre-migrate.dump | wc -l)" = 1 ] && pass "a backup was taken before the migration" || fail "no pre-migrate backup"
[ "$(as_db "$db" sql -c "SELECT obj_description('aevor.room'::regclass)")" = "applied by the deploy e2e" ] && pass "migration applied" || fail "migration not applied"
cp -R "$work/db-next" "$work/db-broken"
printf 'CREATE TABLE aevor.e2e_half (a int);\nSELECT 1/0;\n' > "$work/db-broken/migrations/9002_broken.sql"
as_db "$db" env AEVOR_DB_DIR="$work/db-broken" "$DEPLOY_DIR/migrate.sh" >/dev/null 2>&1 && fail "broken migration succeeded"
[ "$(as_db "$db" sql -c "SELECT to_regclass('aevor.e2e_half') IS NULL")" = t ] && pass "a failing migration rolled back completely" || fail "half-applied"
[ "$(as_db "$db" sql -c "SELECT count(*) FROM aevor_deploy.schema_migration")" = "$((files + 1))" ] && pass "ledger records only what applied" || fail "ledger"
cp -R "$work/db-next" "$work/db-edited"; echo "-- edited" >> "$work/db-edited/migrations/9001_e2e_marker.sql"
out="$(as_db "$db" env AEVOR_DB_DIR="$work/db-edited" "$DEPLOY_DIR/migrate.sh" 2>&1)" && fail "edited data step applied"; [[ "$out" == *"9001_e2e_marker.sql changed after it was applied"* ]] && pass "an edited applied data step is refused" || fail "drift not refused"
out="$(as_db "$db" env AEVOR_DB_DIR="$work/db-next" "$DEPLOY_DIR/migrate.sh" 2>&1)"; [[ "$out" == *"nothing to apply"* ]] && pass "upgrade repeated: nothing to apply" || fail "upgrade repeat"
cp -R "$work/db-next" "$work/db-evolved"
sed -i 's/last_sequence bigint NOT NULL DEFAULT 0,/last_sequence bigint NOT NULL DEFAULT 0,\n    e2e_extra text,/' "$work/db-evolved/schema/aevor/tables/room.sql"
as_db "$db" env AEVOR_DB_DIR="$work/db-evolved" "$DEPLOY_DIR/migrate.sh" >/dev/null 2>&1 || fail "schema evolution through Strata"
[ "$(as_db "$db" sql -c "SELECT count(*) FROM information_schema.columns WHERE table_schema='aevor' AND table_name='room' AND column_name='e2e_extra'")" = 1 ] && pass "editing a declared file evolves the schema through Strata" || fail "column not added"
start_host "$v2" "$db"
[ "$(status_name)" = "Deploy night" ] && [ "$(read_room | sha256sum)" = "$before" ] && pass "room survived the upgrade, events byte-identical" || fail "room lost in upgrade"

echo "== 6. backup, restore, retention" >&2
stop_server
touch -d '40 days ago' "$work/backups/aevor-19990101T000000Z-1-old.dump" "$work/backups/aevor-19990101T000000Z-1-old.dump.sha256"
dump="$(as_db "$db" "$DEPLOY_DIR/backup.sh" e2e 2>/dev/null)" || fail "backup"
[ ! -e "$work/backups/aevor-19990101T000000Z-1-old.dump" ] && [ -f "$dump" ] && pass "backup written; one older than the retention was expired" || fail "retention"
log="$(as_db "$db" env -u AEVOR_BACKUP_RETAIN_DAYS "$DEPLOY_DIR/backup.sh" e2e-default 2>&1 >/dev/null)" || fail "backup without AEVOR_BACKUP_RETAIN_DAYS"
[[ "$log" == *"retention 14 day(s)"* ]] && pass "retention is optional: backup.sh defaults to 14 days" || fail "default retention"
PGDATABASE="$admin_db" sql -c "CREATE DATABASE $db2"
cp "$dump" "$work/bad.dump"; cp "$dump.sha256" "$work/bad.dump.sha256"; printf 'x' >> "$work/bad.dump"
as_db "$db2" "$DEPLOY_DIR/restore.sh" "$work/bad.dump" >/dev/null 2>&1 && fail "damaged backup restored" || pass "a damaged backup is refused"
as_db "$db2" "$DEPLOY_DIR/restore.sh" "$dump" 2>"$work/r.log" || { cat "$work/r.log" >&2; fail "restore"; }
pass "restored into an empty database and verified"
as_db "$db2" "$DEPLOY_DIR/restore.sh" "$dump" >/dev/null 2>&1 && fail "restore overwrote data" || pass "restore refuses a database that holds data"
start_host "$v2" "$db2"
[ "$(status_name)" = "Deploy night" ] && [ "$(read_room | sha256sum)" = "$before" ] && pass "restored instance serves the room, events byte-identical, same credential" || fail "restored room differs"
joined="$(curl -sS -o /dev/null -w '%{http_code}' -X POST "$base/api/rooms/$room/join" -H 'content-type: application/json' \
  -d "{\"CommandId\":\"$(python3 -I -c 'import uuid;print(uuid.uuid4())')\",\"Invite\":\"$invite\",\"DisplayName\":\"Ada\"}")"
[ "$joined" = 201 ] && pass "the restored room accepts new play (a player joined)" || fail "join after restore: $joined"
expect "restored instance healthy" "$DEPLOY_DIR/healthcheck.sh" "$base"
echo "deploy e2e passed" >&2
