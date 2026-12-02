#!/usr/bin/env bash
# Upgrade rehearsal (WI-0211, DF-AEVOR-2026-0022): proves the Strata database
# path against disposable local PostgreSQL databases. Nothing here touches
# aevor_dev or any database it did not create; every database, role, process and
# directory it makes is removed on exit.
#
#   PGHOST=localhost PGUSER=<role with CREATEDB CREATEROLE> PGPASSWORD=... \
#     tools/dev/rehearse-upgrade.sh
#
# Cases (each prints PASS lines; any failure exits non-zero):
#   1  empty database -> current schema through `./dev db` (plan, refusal without
#      approval, approved apply, empty second plan, plan leaves the database as it was)
#   2  a database on a real earlier schema revision ($AEVOR_REHEARSAL_BASELINE,
#      default 9927ac7: before room_lineage/room_purge) holding a room played by
#      the host AT THAT COMMIT -> upgraded -> the CURRENT host resumes it
#   3  an incompatible change fails nonzero, changes nothing, and is retried
#      correctly (schema, backfill, tighten); backup restore
#   4  the promotion mechanics: compile, sign, deploy, drift, tamper, wrong key
# AEVOR_REHEARSAL_OLD_SERVER / AEVOR_REHEARSAL_NEW_SERVER name existing publishes.
# shellcheck source=../../deploy/lib.sh
source "$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)/../../deploy/lib.sh"
need PGHOST PGUSER
export PGPORT="${PGPORT:-5432}" PGDATABASE="${PGDATABASE:-postgres}"
for t in jq curl psql pg_dump pg_restore dotnet python3 git strata; do command -v "$t" >/dev/null || die "$t is required"; done
use_matching_pg_client
require_strata

BASELINE="${AEVOR_REHEARSAL_BASELINE:-9927ac7}"
run="$(od -An -N4 -tx1 /dev/urandom | tr -d ' \n')"
work="$(mktemp -d)"
db1="aevor_rehearsal_${run}_empty"; db2="aevor_rehearsal_${run}_up"; db3="aevor_rehearsal_${run}_evo"
db4="aevor_rehearsal_${run}_restored"; db5="aevor_rehearsal_${run}_art"
app="aevor_rehearsal_app_$run"; app_pw="$(od -An -N12 -tx1 /dev/urandom | tr -d ' \n')"
server_pid=""
pass() { echo "PASS  $*" >&2; }
fail() { echo "FAIL  $*" >&2; exit 1; }
expect() { local label="$1"; shift; "$@" >/dev/null 2>&1 && pass "$label" || fail "$label"; }
refuse() { local label="$1"; shift; if "$@" >/dev/null 2>&1; then fail "$label (it succeeded)"; else pass "$label"; fi; }
admin() { PGDATABASE=postgres sql "$@"; }
in_db() { local d="$1"; shift; PGDATABASE="$d" "$@"; }
dev_db() { local d="$1"; shift; AEVOR_DEV_DB="$d" AEVOR_BACKUP_DIR="$work/backups" "$REPO_DIR/tools/dev/db.sh" "$@"; }
free_port() { python3 -I -c 'import socket;s=socket.socket();s.bind(("127.0.0.1",0));print(s.getsockname()[1])'; }
plan_id() { in_db "$1" bash -c 'source "$0"; strata_plan_id' "$DEPLOY_DIR/lib.sh"; }
fingerprint() { in_db "$1" pg_dump --schema-only --no-owner --no-acl --schema=aevor | grep -v -E '^[\\](un)?restrict ' | sha256sum | cut -d' ' -f1; }
rows() { in_db "$1" sql -c "SELECT count(*) FROM aevor.room"; }
event_digest() { in_db "$1" sql -c "SELECT coalesce(md5(string_agg(room_id||':'||sequence||':'||event_id||':'||payload::text, ',' ORDER BY room_id, sequence)),'none') FROM aevor.room_event"; }

stop_server() { [ -z "$server_pid" ] || { kill "$server_pid" 2>/dev/null || true; wait "$server_pid" 2>/dev/null || true; }; server_pid=""; }
cleanup() {
  stop_server
  for d in "$db1" "$db2" "$db3" "$db4" "$db5"; do admin -c "DROP DATABASE IF EXISTS $d WITH (FORCE)" 2>/dev/null || true; done
  admin -c "DROP ROLE IF EXISTS $app" 2>/dev/null || true
  git -C "$REPO_DIR" worktree remove --force "$work/baseline" 2>/dev/null || true
  rm -rf "$work"
}
trap cleanup EXIT
admin -c "CREATE ROLE $app LOGIN PASSWORD '$app_pw'"

conn() { echo "Host=$PGHOST;Port=$PGPORT;Username=$app;Password=$app_pw;Database=$1"; }
wait_plain() { for _ in $(seq 60); do [ "$(curl -s "$base/health" 2>/dev/null)" = ok ] && return 0; sleep 1; done; return 1; }  # the baseline has no /health/ready
start_host() { # <server dir> <database>
  port="$(free_port)"; base="http://127.0.0.1:$port"
  ASPNETCORE_URLS="$base" AEVOR__DATABASE="$(conn "$2")" dotnet "$1/Aevor.Server.dll" >"$work/host.log" 2>&1 &
  server_pid=$!
  { if [ "${3:-}" = plain ]; then wait_plain; else AEVOR_HEALTH_WAIT=60 "$DEPLOY_DIR/healthcheck.sh" "$base" >/dev/null 2>&1; fi; } || { redact <"$work/host.log" | tail -20 >&2; fail "host healthy on $2"; }
}
api() { # <token> <method> <path> [json]
  local t="$1" m="$2" p="$3"; shift 3
  curl -sS -X "$m" "$base$p" -H "Authorization: Bearer $t" -H 'content-type: application/json' ${1:+-d "$1"}
}
uuid() { python3 -I -c 'import uuid;print(uuid.uuid4())'; }
grant_app() { in_db "$1" sql -v app_role="$app" <<'SQL'
GRANT USAGE ON SCHEMA aevor TO aevor_purger, :"app_role";
GRANT SELECT, INSERT ON ALL TABLES IN SCHEMA aevor TO :"app_role";
GRANT UPDATE ON aevor.room, aevor.seat_credential, aevor.room_invite, aevor.seat_recovery TO :"app_role";
SQL
}

echo "== builds" >&2
if [ -z "${AEVOR_REHEARSAL_OLD_SERVER:-}" ]; then
  git -C "$REPO_DIR" cat-file -e "$BASELINE^{commit}" 2>/dev/null || fail "baseline commit $BASELINE is not in this clone (git fetch it)"
  git -C "$REPO_DIR" worktree add --detach -q "$work/baseline" "$BASELINE"
  git -C "$work/baseline" apply "$REPO_DIR/tools/dev/rehearsal/baseline-offer-rule.patch"
  dotnet publish "$work/baseline/src/Aevor.Server/Aevor.Server.fsproj" -c Release -o "$work/old-server" -v:q -nologo >/dev/null
  old_server="$work/old-server"
else old_server="$AEVOR_REHEARSAL_OLD_SERVER"; fi
mkdir -p "$work/old-db"; git -C "$REPO_DIR" archive "$BASELINE" db | tar -x -C "$work/old-db"
if [ -z "${AEVOR_REHEARSAL_NEW_SERVER:-}" ]; then
  dotnet publish "$REPO_DIR/src/Aevor.Server/Aevor.Server.fsproj" -c Release -o "$work/new-server" -v:q -nologo >/dev/null
  new_server="$work/new-server"
else new_server="$AEVOR_REHEARSAL_NEW_SERVER"; fi
pass "builds: current checkout, and baseline $BASELINE ($(git -C "$REPO_DIR" log -1 --format=%s "$BASELINE" | cut -c1-60))"

echo "== 1. empty database to the current schema through ./dev db" >&2
dev_db "$db1" create >/dev/null
dev_db "$db1" plan >"$work/plan1.log" 2>&1 && fail "plan on an empty database reported nothing to do" || [ $? -eq 3 ] && pass "plan on an empty database: changes pending (exit 3)"
id="$(plan_id "$db1")"
refuse "apply without approval is refused" dev_db "$db1" apply
[ "$(in_db "$db1" sql -c "SELECT to_regclass('aevor.room') IS NULL")" = t ] && pass "the refused apply changed nothing" || fail "refusal changed the database"
dev_db "$db1" apply --approve "$id" >"$work/apply1.log" 2>&1 || { cat "$work/apply1.log" >&2; fail "approved apply"; }
grep -q 'Applied [0-9]* statement' "$work/apply1.log" && pass "approved apply: Strata applied the plan (plan id $id)" || fail "apply output"
out="$(dev_db "$db1" plan 2>&1)" ; [[ "$out" == *"0 change(s)"* ]] && pass "second plan proposes 0 changes" || fail "second plan not empty"
expect "verify passes" dev_db "$db1" verify
before="$(fingerprint "$db1")"; dev_db "$db1" plan >/dev/null 2>&1 || true
[ "$before" = "$(fingerprint "$db1")" ] && [ "$(in_db "$db1" sql -c "SELECT count(*) FROM pg_namespace WHERE nspname LIKE 'strata%'")" = 0 ] && pass "planning leaves the database untouched (schema dump identical, no scratch schema left)" || fail "plan touched the database"
# Exit codes: strata plan 0/1/2 (2 = approval, or no plan at all); strata verify 3 = not the pinned release; this script's --check 3 = pending.
set +e; AEVOR_DEV_DB="aevor_rehearsal_${run}_nosuch" "$REPO_DIR/tools/dev/db.sh" plan >/dev/null 2>&1; s=$?; set -e
[ "$s" -eq 1 ] && pass "a target that does not exist: exit 1 (not mistaken for pending, exit 3)" || fail "missing database exit $s"
cp -R "$REPO_DIR/db" "$work/missing-db"; sed -i 's#"schema/aevor/indexes/command_receipt_room.sql",#"schema/aevor/indexes/command_receipt_room.sql",\n    "schema/aevor/tables/not_there.sql",#' "$work/missing-db/strata.json"
set +e; AEVOR_DB_DIR="$work/missing-db" dev_db "$db1" plan >"$work/noplan.log" 2>&1; s=$?; set -e
[ "$s" -eq 1 ] && grep -q 'could not plan' "$work/noplan.log" && pass "strata plan exits 2 with no plan (unreadable project); migrate reports 'could not plan' and exits 1, not mistaken for approval" || { tail -5 "$work/noplan.log" >&2; fail "no plan (exit $s)"; }
mkdir -p "$work/other-root/.echelon"; printf '{"schemaVersion":1,"tool":"strata","repository":"kemiller2002/strata","installedVersion":"0.0.1","sourceCommit":"0000000000000000000000000000000000000000"}' > "$work/other-root/.echelon/strata.json"
set +e; AEVOR_STRATA_ROOT="$work/other-root" dev_db "$db1" plan >"$work/wrongrel.log" 2>&1; s=$?; set -e
[ "$s" -eq 1 ] && grep -q 'not the release this repository pins' "$work/wrongrel.log" && pass "strata verify exit 3 (not the pinned release) stops every command" || { tail -5 "$work/wrongrel.log" >&2; fail "wrong release (exit $s)"; }
refuse "a non-local or unlisted target is refused" env AEVOR_DEV_DB=postgres "$REPO_DIR/tools/dev/db.sh" plan
refuse "a remote host is refused" env PGHOST=db.example.com "$REPO_DIR/tools/dev/db.sh" status

echo "== 2. earlier schema revision with a played room, upgraded" >&2
admin -c "CREATE DATABASE $db2"
in_db "$db2" sql -f "$DEPLOY_DIR/sql/prepare.sql"
STRATA_PG="$(PGDATABASE=$db2 strata_connection)" strata apply --project "$work/old-db/db" --confirm --approve >"$work/oldschema.log" 2>&1 || fail "building the baseline schema"
grant_app "$db2" >/dev/null
pass "database created at baseline schema revision: $(in_db "$db2" sql -c "SELECT count(*) FROM information_schema.tables WHERE table_schema='aevor'") tables, no room_lineage: $(in_db "$db2" sql -c "SELECT to_regclass('aevor.room_lineage') IS NULL")"
start_host "$old_server" "$db2" plain
created="$(api none POST /api/rooms '{"Name":"Rehearsal table","Rules":{"Package":"aevor-starter","Revision":1}}')"
room="$(jq -r .Room <<<"$created")"; gm="$(jq -r .Credential <<<"$created")"; invite="$(jq -r .Invite <<<"$created")"
join() { api none POST "/api/rooms/$room/join" "{\"CommandId\":\"$(uuid)\",\"Invite\":\"$invite\",\"DisplayName\":\"$1\"}"; }
j1="$(join Ada)"; j2="$(join Ben)"
ada="$(jq -r .Credential <<<"$j1")"; ada_seat="$(jq -r .Seat <<<"$j1")"; ben="$(jq -r .Credential <<<"$j2")"
sub() { api "$1" POST "/api/rooms/$room/commands" "{\"CommandId\":\"$2\",\"BasedOn\":$3,\"Command\":$4}"; }
seq() { api "$gm" GET "/api/rooms/$room/status" | jq -r .Sequence; }
sub "$gm" "$(uuid)" "$(seq)" '"StartSession"' >/dev/null
sub "$gm" "$(uuid)" "$(seq)" '{"kind":"TriggerDraws","fields":{"occasion":"OpeningDeal","occurrence":"opening-1"}}' >/dev/null
sub "$gm" "$(uuid)" "$(seq)" "{\"kind\":\"OfferCards\",\"fields\":{\"award\":\"offer-1\",\"rule\":\"offer\",\"recipient\":\"$ada_seat\"}}" >/dev/null
[ "$(api "$gm" GET "/api/rooms/$room/status" | jq -r '.Rules.Revision')" = 1 ] && pass "room $room on rules revision 1; $(seq) events; GM, 2 players, opening deal, one outstanding offer" || fail "seed room"
snap() { api "$1" GET "/api/rooms/$room/snapshot"; }
for who in gm ada ben; do snap "${!who}" >"$work/before-$who.json"; done
offer="$(jq -c '.View[] | select(.Event|type=="object") | select(.Event.kind=="OfferMade") | .Event.fields' "$work/before-ada.json")"
[ -n "$offer" ] && [ "$(jq '[.View[]|select(.Event|type=="object")|select(.Event.kind=="OfferMade")]|length' "$work/before-ben.json")" = 0 ] && pass "Ada sees the offer; Ben does not (private hands)" || fail "offer visibility before upgrade"
offer_id="$(jq -r .Item1 <<<"$offer")"; keep="$(jq -r '.offered[0]' <<<"$offer")"
stop_server
ev_before="$(event_digest "$db2")"; rooms_before="$(rows "$db2")"

dev_db "$db2" plan >"$work/plan2.log" 2>&1 && fail "baseline database reported current" || [ $? -eq 3 ] || fail "plan exit"
plan_json="$(in_db "$db2" bash -c 'source "$0"; STRATA_PG="$(strata_connection)" strata plan --project "$DB_DIR" --json --brief 2>/dev/null' "$DEPLOY_DIR/lib.sh" || true)"
changes="$(jq '.changeCount' <<<"$plan_json")"
if jq -e '[.changes[]] as $c | all(["room_lineage","room_purge","fault_log"][]; . as $t | any($c[]; test("^create-table +aevor\\." + $t + "$"))) and (any($c[]; test("^(drop|remove)")) | not)' <<<"$plan_json" >/dev/null; then
  pass "plan against the baseline database creates room_lineage, room_purge and fault_log, with no drops: $changes change(s)"
else
  echo "$plan_json" | head -c 1500 >&2; head -30 "$work/plan2.log" >&2; fail "plan content"
fi
id2="$(plan_id "$db2")"
dev_db "$db2" apply --approve "$id2" >"$work/apply2.log" 2>&1 || { cat "$work/apply2.log" >&2; fail "upgrade apply"; }
ls "$work/backups"/*pre-migrate.dump >/dev/null 2>&1 && pass "a backup was taken before the upgrade" || fail "no pre-migrate backup"
[ "$(event_digest "$db2")" = "$ev_before" ] && [ "$(rows "$db2")" = "$rooms_before" ] && pass "upgrade preserved every event row byte for byte (append-only history intact)" || fail "events changed"
out="$(dev_db "$db2" plan 2>&1)"; [[ "$out" == *"0 change(s)"* ]] && pass "second plan after the upgrade proposes 0 changes" || fail "second plan not empty"
dev_db "$db2" apply >/dev/null 2>&1 && [ "$(event_digest "$db2")" = "$ev_before" ] && pass "repeating apply changes nothing and preserves the data" || fail "repeat apply"
grant_app "$db2" >/dev/null
expect "verify after upgrade" dev_db "$db2" verify

start_host "$new_server" "$db2"
resumed="$(api none POST /api/resumable "{\"Credentials\":[\"$gm\"],\"Query\":null}")"
jq -e --arg r "$room" '.. | strings | select(. == $r)' <<<"$resumed" >/dev/null && pass "the current host lists the saved room as resumable" || { echo "$resumed" | head -c 300 >&2; fail "resumable"; }
st="$(api "$ada" GET "/api/rooms/$room/status")"
[ "$(jq -r '.Rules.Package' <<<"$st")" = aevor-starter ] && [ "$(jq -r '.Rules.Revision' <<<"$st")" = 1 ] && [ "$(jq -r .State <<<"$st")" = Active ] && pass "room resumed: identity $room, rules revision aevor-starter r1, state Active, sequence $(jq -r .Sequence <<<"$st")" || fail "status after upgrade"
# The "before" snapshot is read from the baseline host and the "after" from the
# current one. The current host's projected events carry one intended addition
# (DF-AEVOR-2026-0015, decision 15): an EventId on every event the seat may
# read (null on a hidden one, like its other fields). Compare like with like by
# dropping exactly that field from both sides
# and nothing else: every other field of every event, the order, the hands and
# the offer must still be byte-identical. The EventId itself is checked below.
norm_snapshot() { jq -S '.View |= map(del(.EventId))' "$1"; }
for who in gm ada ben; do
  snap "${!who}" >"$work/after-$who.json"
  [ "$(norm_snapshot "$work/before-$who.json" | sha256sum)" = "$(norm_snapshot "$work/after-$who.json" | sha256sum)" ] || fail "$who's projected state changed across the upgrade"
  # The new field is present exactly on the events the seat may read, and the baseline sent none.
  jq -e '[.View[] | ((.Event != null) == (.EventId != null))] | all' "$work/after-$who.json" >/dev/null || fail "$who: EventId is not present exactly on visible events"
  jq -e '[.View[] | .EventId != null] | any | not' "$work/before-$who.json" >/dev/null || fail "$who: the baseline sent an EventId"
done
pass "every seat's projected state (events in order, hands, offer) is identical before and after, apart from the EventId now sent on the events the seat may read"
cmd="$(uuid)"; keepjson="{\"kind\":\"KeepOffered\",\"fields\":{\"Item1\":\"$offer_id\",\"keep\":[\"$keep\"]}}"
r1="$(sub "$ada" "$cmd" "$(seq)" "$keepjson")"; n1="$(seq)"
[ "$(jq -r .kind <<<"$r1")" = Accepted ] && pass "the outstanding draw is finished after the upgrade (accepted, sequence $n1)" || { echo "$r1" >&2; fail "keep offered"; }
r2="$(sub "$ada" "$cmd" "$(seq)" "$keepjson")"
[ "$(seq)" = "$n1" ] && [ "$(jq -r '.fields.First // .fields.Outcome.fields.First // empty' <<<"$r2")" = "$(jq -r '.fields.First' <<<"$r1")" ] && pass "retrying the same command id returns the same result and adds no event" || { echo "$r1 / $r2" >&2; fail "retry not idempotent"; }
r3="$(sub "$ada" "$(uuid)" "$(seq)" "$keepjson")"
[ "$(jq -r .kind <<<"$r3")" = Rejected ] && pass "a new command id for the same offer is refused (finished once)" || fail "second keep accepted"
snap "$ben" | jq -e '[.View[]|select(.Event|type=="object")|select(.Event.kind=="CardMoved")|select(.Event.fields.to.fields.Item|type=="array")]|length==0' >/dev/null && pass "Ben still sees none of Ada's private cards" || fail "privacy after upgrade"
new="$(api none POST /api/rooms '{"Name":"After the upgrade","Rules":{"Package":"aevor-starter","Revision":1}}')"
[ -n "$(jq -r .Room <<<"$new")" ] && [ "$(jq -r .kind <<<"$new")" != Rejected ] && pass "a new room can be created after the upgrade" || fail "new room"
stop_server

echo "== 3. incompatible change, recovery, backfill" >&2
admin -c "CREATE DATABASE $db3"
dev_db "$db3" apply --approve "$(plan_id "$db3")" >/dev/null 2>&1 || fail "evo database"
in_db "$db3" sql -c "INSERT INTO aevor.room (room_id,name,rules_package,rules_revision,created_at) VALUES ('keep-1','Saved','aevor-starter',1,now())"
cp -R "$REPO_DIR/db" "$work/evo-db"; export AEVOR_STRATA_ROOT="$REPO_DIR"
room_sql="$work/evo-db/schema/aevor/tables/room.sql"; cp "$room_sql" "$work/room.sql.orig"
sed -i 's/last_sequence bigint NOT NULL DEFAULT 0,/last_sequence bigint NOT NULL DEFAULT 0,\n    rehearsal_note text NOT NULL,/' "$room_sql"
fp="$(fingerprint "$db3")"
set +e; AEVOR_DB_DIR="$work/evo-db" dev_db "$db3" apply >"$work/fail.log" 2>&1; status=$?; set -e
[ "$status" -ne 0 ] && pass "NOT NULL column without a default on a populated table: apply exits $status" || fail "incompatible change succeeded"
grep -q '23502' "$work/fail.log" && grep -q 'rolled back' "$work/fail.log" && pass "diagnostic names the PostgreSQL error (23502, null values) and says it rolled back" || { cat "$work/fail.log" >&2; fail "diagnostic"; }
[ "$fp" = "$(fingerprint "$db3")" ] && [ "$(rows "$db3")" = 1 ] && pass "database state after the failure: unchanged (schema dump identical, saved room still there)" || fail "failure changed the database"
grep -q 'Password=' "$work/fail.log" && fail "a password-like string reached the log" || pass "the failure log holds no connection string or password"
# Observed, not asserted: Strata 0.1.1 classes the failed change above as ALLOW (upstream report
# kemiller2002/strata#40). If a later pin changes the verdict, this line records it for the reviewer.
verdict="$(AEVOR_DB_DIR="$work/evo-db" in_db "$db3" bash -c 'source "$0"; STRATA_PG="$(strata_connection)" strata plan --project "$DB_DIR" --json --brief 2>/dev/null' "$DEPLOY_DIR/lib.sh" | jq -r .verdict || true)"
echo "NOTE  plan verdict for NOT NULL without a default on a populated table (before staging): ${verdict:-none}; upstream kemiller2002/strata#40" >&2
echo "CREATE TABLE aevor.broken (id int PRIMARY KEY, x nosuchtype);" > "$work/evo-db/schema/aevor/tables/broken.sql"
cp "$room_sql" "$work/room.sql.notnull"; cp "$work/room.sql.orig" "$room_sql"
sed -i 's#"schema/aevor/tables/command_receipt.sql",#"schema/aevor/tables/broken.sql",\n    "schema/aevor/tables/command_receipt.sql",#' "$work/evo-db/strata.json"
set +e; AEVOR_DB_DIR="$work/evo-db" dev_db "$db3" apply >"$work/fail2.log" 2>&1; status=$?; set -e
[ "$status" -ne 0 ] && grep -q '42704' "$work/fail2.log" && [ "$fp" = "$(fingerprint "$db3")" ] && pass "a broken declaration (unknown type): exit $status, 42704 reported, database unchanged" || { cat "$work/fail2.log" >&2; fail "broken declaration"; }
rm "$work/evo-db/schema/aevor/tables/broken.sql"; cp "$REPO_DIR/db/strata.json" "$work/evo-db/strata.json"
# The supported staged change (traceable to kemiller2002/strata#40): 1) nullable column (Strata),
# 2) a retry-safe backfill data step, validate every row, 3) enforce the requirement (Strata).
sed -i 's/last_sequence bigint NOT NULL DEFAULT 0,/last_sequence bigint NOT NULL DEFAULT 0,\n    rehearsal_note text,/' "$room_sql"
AEVOR_DB_DIR="$work/evo-db" dev_db "$db3" apply >"$work/stage1.log" 2>&1 || { cat "$work/stage1.log" >&2; fail "stage 1"; }
[ "$(in_db "$db3" sql -c "SELECT count(*) FROM aevor.room WHERE rehearsal_note IS NULL")" = 1 ] && pass "stage 1 (Strata): nullable column added; existing row kept, value NULL" || fail "stage 1"
# The repository's own data steps (db/migrations, applied with the schema above) are already in the
# ledger; the rehearsal's step must be exactly one more.
steps_before="$(in_db "$db3" sql -c "SELECT count(*) FROM aevor_deploy.schema_migration WHERE file LIKE 'migrations/%'")"
mkdir -p "$work/evo-db/migrations"
echo "UPDATE aevor.room SET rehearsal_note = 'backfilled' WHERE rehearsal_note IS NULL;" > "$work/evo-db/migrations/0001_rehearsal_backfill.sql"
AEVOR_DB_DIR="$work/evo-db" dev_db "$db3" apply >/dev/null 2>&1 || fail "stage 2"
AEVOR_DB_DIR="$work/evo-db" dev_db "$db3" apply >/dev/null 2>&1 || fail "stage 2 repeat"
[ "$(in_db "$db3" sql -c "SELECT count(*) FROM aevor.room WHERE rehearsal_note IS NULL")" = 0 ] && [ "$(in_db "$db3" sql -c "SELECT count(*) FROM aevor_deploy.schema_migration WHERE file LIKE 'migrations/%'")" = "$((steps_before + 1))" ] && pass "stage 2 (reviewed data step): backfilled once; a repeat ran nothing (the ledger gained exactly one step)" || fail "stage 2"
# Strata 0.1.1 cannot write a nullability change (it classes it "unclassified" and REFUSES), so the
# tightening is declared as the CHECK constraint it can add: validated against the rows, atomically.
cp "$room_sql" "$work/room.sql.nullable"
sed -i 's/^    CONSTRAINT room_pkey PRIMARY KEY (room_id),/    CONSTRAINT room_pkey PRIMARY KEY (room_id),\n    CONSTRAINT room_rehearsal_note_required CHECK (rehearsal_note IS NOT NULL),/' "$room_sql"
export AEVOR_DB_DIR="$work/evo-db"
in_db "$db3" sql -c "INSERT INTO aevor.room (room_id,name,rules_package,rules_revision,created_at) VALUES ('late-1','Written between stages','aevor-starter',1,now())"
dev_db "$db3" apply >/dev/null 2>&1 && fail "the gate let an unreviewed constraint through" || pass "stage 3: adding a constraint existing rows may violate requires approval (Strata: verify no row violates it, then approve)"
dev_db "$db3" apply --approve "$(plan_id "$db3")" >"$work/stage3a.log" 2>&1 && fail "constraint added while a row violates it" || { grep -q '23514' "$work/stage3a.log" && pass "stage 3 early: a row still NULL makes Strata's CHECK fail (23514), rolled back; nothing tightened"; } || { tail -15 "$work/stage3a.log" >&2; fail "stage 3 early"; }
in_db "$db3" sql -c "UPDATE aevor.room SET rehearsal_note = 'late' WHERE rehearsal_note IS NULL"
[ "$(in_db "$db3" sql -c "SELECT count(*) FROM aevor.room WHERE rehearsal_note IS NULL")" = 0 ] && pass "stage 3 validation: 0 existing rows violate the requirement, so enforcing it is safe" || fail "validation before enforcement"
dev_db "$db3" apply --approve "$(plan_id "$db3")" >"$work/stage3.log" 2>&1 && pass "stage 3 (Strata): the constraint is added once no row violates it" || { tail -25 "$work/stage3.log" >&2; fail "stage 3"; }
dev_db "$db3" plan >"$work/conv.log" 2>&1; grep -q "0 change(s)" "$work/conv.log" && pass "converged: plan proposes 0 changes" || { grep -v "^  " "$work/conv.log" | head -12 >&2; sed -n "/proposes\\|differs/p" "$work/conv.log" >&2; fail "evo convergence"; }
refuse "the constraint now rejects a NULL" in_db "$db3" sql -c "INSERT INTO aevor.room (room_id,name,rules_package,rules_revision,created_at) VALUES ('bad','x','p',1,now())"
unset AEVOR_STRATA_ROOT AEVOR_DB_DIR
dump="$(ls -tr "$work/backups"/*pre-migrate.dump | head -1)"
admin -c "CREATE DATABASE $db4"
AEVOR_DEV_DB="$db4" AEVOR_BACKUP_DIR="$work/backups" "$REPO_DIR/tools/dev/db.sh" recover --from "$dump" >"$work/restore.log" 2>&1 \
  && fail "an older backup migrated forward without approval"
grep -q 'requires approval' "$work/restore.log" && [ "$(event_digest "$db4")" = "$ev_before" ] && pass "recovery from backup: the pre-upgrade dump restored (events identical) and migrate stopped for approval of the plan to the current schema" || { tail -12 "$work/restore.log" >&2; fail "restore from backup"; }
AEVOR_STRATA_APPROVE="$(plan_id "$db4")" AEVOR_DEV_DB="$db4" AEVOR_BACKUP_DIR="$work/backups" "$REPO_DIR/tools/dev/db.sh" apply >"$work/restore2.log" 2>&1 && expect "restored database migrates forward and verifies" dev_db "$db4" verify || { tail -15 "$work/restore2.log" >&2; fail "restored database migrate"; }

echo "== 4. artifact: compile, sign, deploy, drift" >&2
art="$work/aevor.strata"; key="$work/test.key"; pub="$work/test.pub"
admin -c "CREATE DATABASE $db5"
cs() { PGDATABASE="$1" strata_connection; }
STRATA_PG="$(cs "$db5")" strata compile --project "$REPO_DIR/db" --out "$art" >/dev/null 2>&1 && pass "compiled db/ to an artifact: sha256 $(sha "$art")" || fail "compile"
strata keygen --key "$key" --public-key "$pub" >/dev/null 2>&1; strata sign --artifact "$art" --key "$key" >/dev/null 2>&1 && pass "signed with a temporary test key (generated in this run, never stored)" || fail "sign"
d() { STRATA_PG="$(cs "$db5")" strata deploy --artifact "${2:-$art}" --public-key "${3:-$pub}" --require-signature "$1"; }
set +e; d --confirm >"$work/d1.log" 2>&1; s=$?; set -e
[ "$s" -eq 2 ] && grep -qi 'requires-approval' "$work/d1.log" && pass "deploy surfaces the finding that needs approval and stops (exit 2); --approve is not in the default path" || fail "deploy without approval: exit $s"
cp "$art" "$work/tampered.strata"; printf 'x' | dd of="$work/tampered.strata" bs=1 seek=100 conv=notrunc 2>/dev/null
refuse "a tampered artifact is refused" d --confirm "$work/tampered.strata"
strata keygen --key "$work/other.key" --public-key "$work/other.pub" >/dev/null 2>&1
refuse "a valid artifact is refused against a different public key" d --confirm "$art" "$work/other.pub"
cp "$REPO_DIR/db/strata.json" "$work/unsigned-check.json"; STRATA_PG="$(cs "$db5")" strata compile --project "$REPO_DIR/db" --out "$work/unsigned.strata" >/dev/null 2>&1
refuse "an unsigned artifact is refused when a signature is required" d --confirm "$work/unsigned.strata"
[ "$(in_db "$db5" sql -c "SELECT to_regclass('aevor.room') IS NULL")" = t ] && pass "none of the refusals changed the target" || fail "a refusal changed the target"
STRATA_PG="$(cs "$db5")" strata deploy --artifact "$art" --public-key "$pub" --require-signature --confirm --approve >"$work/d2.log" 2>&1 && pass "deploy with explicit approval (the owner gate): applied" || { redact <"$work/d2.log" | tail >&2; fail "approved deploy"; }
set +e; STRATA_PG="$(cs "$db5")" strata drift --artifact "$art" >"$work/drift1.log" 2>&1; s=$?; set -e
[ "$s" -eq 0 ] && pass "drift after deploy: exit 0, no drift ($(grep -c 'NOT COMPARED\|not-compared' "$work/drift1.log" || true) not-compared notes)" || fail "drift exit $s"
in_db "$db5" sql -c "ALTER TABLE aevor.room ADD COLUMN out_of_band text"
set +e; STRATA_PG="$(cs "$db5")" strata drift --artifact "$art" >"$work/drift2.log" 2>&1; s=$?; set -e
[ "$s" -eq 1 ] && pass "out-of-band change: drift exits 1 (differs), distinct from 0 (matches) and 2 (could not tell)" || fail "drift after change: exit $s"
echo "rehearsal passed" >&2
