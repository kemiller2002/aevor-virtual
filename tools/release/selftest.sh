#!/usr/bin/env bash
# Self-test of the database release path, with no real secrets (WI-0212).
#
# Needs: strata (the pinned release), psql, jq, openssl, and a PostgreSQL 16
# server whose superuser login is in PGHOST/PGPORT/PGUSER/PGPASSWORD. It makes
# its own key pair (never committed, deleted on exit) and disposable databases
# st_* standing in for staging and production, and drops them on exit.
#
# It runs the SAME scripts the release workflow runs (db-artifact.sh,
# db-target.sh) and asserts: a first deploy stops for approval and changes
# nothing; the plan id unlocks it; an additive upgrade passes with no approval;
# staging and production receive the same digest; a tampered, unsigned or
# wrongly signed artifact is rejected and the target is unchanged; a failed
# deployment rolls back and the chain stops before production, which stays
# untouched; drift reports differs, indeterminate and could-not-compare apart.
set -uo pipefail
root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
t="$(mktemp -d)"; fails=0; n=0
dbs=(st_cmp st_stg st_prd st_sig st_chain_stg st_chain_prd)
cleanup() { [ -n "${KEEP:-}" ] && { echo "kept $t"; return; }; for d in "${dbs[@]}"; do psql -d postgres -qc "drop database if exists $d" >/dev/null 2>&1; done; rm -rf "$t"; }
trap cleanup EXIT
: "${PGHOST:?}" "${PGUSER:?}" "${PGPASSWORD:?}"; export PGPORT="${PGPORT:-5432}"

conn() { echo "Host=$PGHOST;Port=$PGPORT;Username=$PGUSER;Password=$PGPASSWORD;Database=$1"; }
ok()   { n=$((n+1)); echo "ok   $n - $1"; }
bad()  { n=$((n+1)); fails=$((fails+1)); echo "FAIL $n - $1" >&2; }
expect_eq() { if [ "$1" = "$2" ]; then ok "$3"; else bad "$3 (got '$1', want '$2')"; fi; }
fp() { psql -d "$1" -Atc "select coalesce(md5(string_agg(table_schema||'.'||table_name||'.'||column_name||':'||data_type, ',' order by 1)),'empty') from information_schema.columns where table_schema='aevor'"; }
# run db-target.sh against database $1 (label $2); prints the exit code
target() { local db="$1" label="$2" art="$3"; shift 3
  AEVOR_TARGET_PG="$(conn "$db")" "$root/tools/release/db-target.sh" "$@" --env "$label" --artifact "$art" --out "$t/out/$label" >"$t/log.$label" 2>&1; echo $?; }
deploy() { local db="$1" label="$2" art="$3"; shift 3
  target "$db" "$label" "$art" deploy --public-key "$t/k1.pub" --expect-sha256 "$(sha256sum "$art" | cut -d' ' -f1)" "$@"; }
mk() { psql -d postgres -qc "create database $1" >/dev/null; }
field() { jq -r "$2" "$t/out/$1/deployment.json"; }

cd "$root"
strata keygen --key "$t/k1.pem" --public-key "$t/k1.pub" >/dev/null && strata keygen --key "$t/k2.pem" --public-key "$t/k2.pub" >/dev/null || { echo "keygen failed"; exit 1; }
mk st_cmp
build() { AEVOR_DB_PROJECT="$1" AEVOR_COMPILE_PG="$(conn st_cmp)" tools/release/db-artifact.sh build --out "$2" >/dev/null 2>"$2.err" || { cat "$2.err" >&2; return 1; }; }

# ---- fixtures: v1 is the real db/; v2 adds a nullable column; v3 a NOT NULL one
build "$root/db" "$t/b1" || exit 1
for v in 2 3; do cp -r "$root/db" "$t/db$v"; done
sed -i 's/^    last_sequence bigint NOT NULL DEFAULT 0,/&\n    note text,/' "$t/db2/schema/aevor/tables/room.sql"
sed -i 's/^    last_sequence bigint NOT NULL DEFAULT 0,/&\n    note text,\n    release_tag text NOT NULL,/' "$t/db3/schema/aevor/tables/room.sql"
build "$t/db2" "$t/b2" || exit 1; build "$t/db3" "$t/b3" || exit 1
for v in 1 2 3; do cp "$t/b$v/aevor.strata" "$t/v$v.strata"; strata sign --artifact "$t/v$v.strata" --key "$t/k1.pem" >/dev/null || exit 1; done
# build once: the digest names the bytes CI built; a later build need not be byte-identical
canon() { jq -S 'del(.integrity) | walk(if type == "array" then sort_by(tojson) else . end)' "$1"; }
build "$root/db" "$t/b1again" && expect_eq "$(canon "$t/b1again/aevor.strata" | sha256sum)" "$(canon "$t/b1/aevor.strata" | sha256sum)" "two builds of db/ agree on content (byte order of lists may differ)"
cp "$t/v1.strata" "$t/tamper.strata"; sed -i '0,/room_purge/s//room_purgf/' "$t/tamper.strata"
cp "$t/b1/aevor.strata" "$t/unsigned.strata"
cp "$t/b1/aevor.strata" "$t/wrongkey.strata"; strata sign --artifact "$t/wrongkey.strata" --key "$t/k2.pem" >/dev/null

# ---- S1: a first deploy stops for approval; only the named plan id unlocks it
mk st_stg; mk st_prd
rc=$(deploy st_stg staging "$t/v1.strata"); expect_eq "$rc" 2 "S1 fresh staging: requires approval stops the job (exit 2)"
expect_eq "$(fp st_stg)" empty "S1 nothing was changed while approval was missing"
expect_eq "$(field staging .outcome | cut -c1-17)" "REQUIRES APPROVAL" "S1 outcome recorded"
plan="$(field staging .planId)"; [ "${#plan}" = 64 ] && ok "S1 the plan id is printed" || bad "S1 plan id missing"
rc=$(deploy st_stg staging "$t/v1.strata" --approve-plan 0000); expect_eq "$rc" 2 "S1 a wrong plan id does not approve"
expect_eq "$(fp st_stg)" empty "S1 still unchanged after a wrong plan id"
rc=$(deploy st_stg staging "$t/v1.strata" --approve-plan "$plan"); expect_eq "$rc" 0 "S1 the named plan id approves, applies and drift is clean"
grep -q "approval: plan $plan" "$t/log.staging" && ok "S1 Strata's --approve was reached only with the explicit plan id" || bad "S1 approved apply not logged with its plan id"
expect_eq "$(field staging .approvalSupplied)" true "S1 approval recorded as explicitly supplied"
expect_eq "$(field staging .drift | cut -c1-4)" none "S1 drift after deploy: none"
deploy st_prd production "$t/v1.strata" >/dev/null; prod_plan="$(field production .planId)"
rc=$(deploy st_prd production "$t/v1.strata" --approve-plan "$prod_plan"); expect_eq "$rc" 0 "S1 production applies with its own plan id"
expect_eq "$(field staging .artifactSha256)" "$(field production .artifactSha256)" "S1 staging and production received the same digest"
expect_eq "$(field production .artifactSha256)" "$(sha256sum "$t/v1.strata" | cut -d' ' -f1)" "S1 the recorded digest is the signed file's"

# ---- S2: an additive upgrade passes the default path with no approval
for e in "st_stg staging" "st_prd production"; do set -- $e
  rc=$(deploy "$1" "$2" "$t/v2.strata"); expect_eq "$rc" 0 "S2 $2 upgrade to v2 without --approve (exit 0)"
  expect_eq "$(field "$2" .approvalSupplied)/$(field "$2" .applied)" false/true "S2 $2 applied with no approval"
done
expect_eq "$(psql -d st_prd -Atc "select count(*) from information_schema.columns where table_schema='aevor' and table_name='room' and column_name='note'")" 1 "S2 the column exists in production"
rc=$(deploy st_stg staging "$t/v2.strata"); expect_eq "$rc/$(field staging .applied)" 0/false "S2 re-running a deployed release applies nothing"

# ---- S3: signature rejection leaves the target unchanged
mk st_sig; before="$(fp st_sig)"; stg_before="$(fp st_stg)"
for c in tamper unsigned wrongkey; do
  rc=$(deploy st_sig "sig-$c" "$t/$c.strata" --approve-plan anything); expect_eq "$rc" 3 "S3 $c artifact is refused (exit 3)"
done
expect_eq "$(fp st_sig)" "$before" "S3 the fresh target is unchanged"
for c in tamper unsigned wrongkey; do rc=$(deploy st_stg "sig2-$c" "$t/$c.strata"); expect_eq "$rc" 3 "S3 $c refused against populated staging"; done
expect_eq "$(fp st_stg)" "$stg_before" "S3 populated staging unchanged"
rc=$(target st_sig digest "$t/v1.strata" deploy --public-key "$t/k2.pub" --expect-sha256 "$(sha256sum "$t/v1.strata" | cut -d' ' -f1)"); expect_eq "$rc" 3 "S3 a different trusted public key rejects a good signature"
rc=$(target st_sig digest2 "$t/v1.strata" deploy --public-key "$t/k1.pub" --expect-sha256 "$(printf 0%.0s {1..64})"); expect_eq "$rc" 3 "S3 bytes that differ from the recorded digest are refused"
expect_eq "$(fp st_sig)" "$before" "S3 still unchanged"

# ---- S4: a failed deployment stops the chain; production is never touched
mk st_chain_stg; mk st_chain_prd
for d in st_chain_stg st_chain_prd; do
  deploy "$d" "c-$d" "$t/v1.strata" >/dev/null; p=$(field "c-$d" .planId); deploy "$d" "c-$d" "$t/v1.strata" --approve-plan "$p" >/dev/null
  psql -d "$d" -qc "insert into aevor.room (room_id,name,rules_package,rules_revision,created_at) values ('r1','n','p',1,now())"
done
stg_fp="$(fp st_chain_stg)"; prd_fp="$(fp st_chain_prd)"; rm -rf "$t/out/c-st_chain_prd"
reached_prod=no; chain=0
rc=$(deploy st_chain_stg c-st_chain_stg "$t/v3.strata"); expect_eq "$rc" 4 "S4 staging apply fails and rolls back (exit 4)"
if [ "$rc" -eq 0 ]; then reached_prod=yes; deploy st_chain_prd c-st_chain_prd "$t/v3.strata" >/dev/null; fi   # the job graph: production needs staging
expect_eq "$reached_prod" no "S4 the chain does not advance to production"
expect_eq "$(fp st_chain_stg)" "$stg_fp" "S4 staging schema unchanged (rolled back)"
expect_eq "$(psql -d st_chain_stg -Atc 'select count(*) from aevor.room')" 1 "S4 staging data intact"
expect_eq "$(fp st_chain_prd)" "$prd_fp" "S4 production schema untouched"
[ ! -e "$t/out/c-st_chain_prd/deployment.json" ] && ok "S4 no production deployment record exists" || bad "S4 production record exists"
grep -q 'ROLLED BACK' "$t/out/c-st_chain_stg/deploy.log" && ok "S4 Strata's diagnostics are preserved" || bad "S4 diagnostics missing"

# ---- S5: drift reports differs, indeterminate and could-not-compare apart
rc=$(target st_stg d-ok "$t/v2.strata" drift); expect_eq "$rc" 0 "S5 drift: matches (exit 0)"
[ -s "$t/out/d-ok/not-compared.md" ] && ok "S5 what Strata could not compare is listed even when nothing drifts" || bad "S5 not-compared list empty"
psql -d st_stg -qc "alter table aevor.room add column zz int"
rc=$(target st_stg d-diff "$t/v2.strata" drift); expect_eq "$rc" 5 "S5 drift: DIFFERS is exit 5"
grep -q 'zz' "$t/out/d-diff/diagnostic.txt" && ok "S5 the difference is named" || bad "S5 difference not named"
psql -d st_stg -qc "alter table aevor.room drop column zz"
rc=$(target st_gone d-ind "$t/v2.strata" drift); expect_eq "$rc" 6 "S5 drift: INDETERMINATE is exit 6, not 5"
grep -q INDETERMINATE "$t/out/d-ind/deployment.json" && ok "S5 indeterminate is labelled as such" || bad "S5 label"

# ---- S6: the default path never approves or drops
if grep -v '^[[:space:]]*#' tools/release/db-target.sh .github/workflows/release-database.yml | grep -q -- '--allow-drops'; then bad "S6 --allow-drops appears"; else ok "S6 --allow-drops appears nowhere in the release path"; fi
grep -v '^[[:space:]]*#' .github/workflows/release-database.yml | grep -qP -- '--approve(?!-plan)\b' && bad "S6 the workflow passes --approve" || ok "S6 the workflow never passes --approve itself"
if grep -q 'approval: none' "$t/log.production"; then ok "S6 the default apply logged 'approval: none'"; else bad "S6 default apply log"; fi

echo; echo "$((n-fails))/$n passed"; [ "$fails" -eq 0 ]
