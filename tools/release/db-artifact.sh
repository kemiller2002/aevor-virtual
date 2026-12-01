#!/usr/bin/env bash
# Build the database release artifact from db/ (WI-0212, DF-AEVOR-2026-0022).
#
#   tools/release/db-artifact.sh identity
#       Check that the strata on PATH is the release conditor.json pins.
#   tools/release/db-artifact.sh build --out <dir>
#       identity, then `strata compile --project db` against a PostgreSQL 16
#       server, twice (the two must agree on content; see the note below),
#       then write <dir>/aevor.strata, <dir>/aevor.strata.sha256 (sha256sum -c
#       format) and <dir>/build.json. The connection comes from
#       AEVOR_COMPILE_PG (an Npgsql connection string for any database on a
#       PostgreSQL 16 server; compile never reads a target's schema). The
#       artifact records its compiling server, and the build refuses non-16.
#
# Exit: 0 built / identity holds; 1 anything else, with a message on stderr.
set -uo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
project="${AEVOR_DB_PROJECT:-db}"
die() { echo "::error::$*" >&2; exit 1; }
say() { echo "db-artifact: $*" >&2; }

identity() {
  command -v strata >/dev/null || die "strata is not on PATH; install it with the install-strata action (Conditor)."
  local want have status=0 out
  want="$(jq -r '.components[] | select(.id=="strata") | .version' "$root/conditor.json")"
  [ -n "$want" ] && [ "$want" != null ] || die "conditor.json does not pin strata."
  out="$(strata verify --root "$root" 2>&1)" || status=$?
  [ "$status" -eq 0 ] || { echo "$out" >&2; die "strata verify --root failed (exit $status): the installed Strata is not the pinned release."; }
  have="$(jq -r .releaseVersion <<<"$out")"
  [ "$have" = "$want" ] || die "strata reports release '$have'; conditor.json pins '$want'."
  jq -e '.healthy == true' <<<"$out" >/dev/null || die "strata verify --root reports an unhealthy installation."
  say "strata $have verified against conditor.json"
  STRATA_VERIFY_JSON="$out"
}

build() {
  local out_dir=""
  while [ $# -gt 0 ]; do
    case "$1" in
      --out) out_dir="${2:-}"; shift 2 ;;
      *) die "unknown argument: $1" ;;
    esac
  done
  [ -n "$out_dir" ] || die "build needs --out <dir>"
  [ -n "${AEVOR_COMPILE_PG:-}" ] || die "AEVOR_COMPILE_PG (a PostgreSQL 16 connection string) is not set."
  identity

  mkdir -p "$out_dir"
  local first second
  first="$(mktemp -d)"; second="$(mktemp -d)"
  trap 'rm -rf "$first" "$second"' RETURN
  ( cd "$root" && STRATA_PG="$AEVOR_COMPILE_PG" strata compile --project "$project" --out "$first/aevor.strata" >&2 ) \
    || die "strata compile failed; nothing was written."
  ( cd "$root" && STRATA_PG="$AEVOR_COMPILE_PG" strata compile --project "$project" --out "$second/aevor.strata" >&2 ) \
    || die "strata compile failed on the second pass."
  # Strata 0.1.1 does not emit some lists (the check constraints of a table) in a
  # stable order, so two compiles can differ in bytes while meaning the same. The
  # release never relies on byte equality (CI's bytes are promoted by digest); the
  # second compile only proves the two agree on content, order and the integrity
  # digest aside.
  canon() { jq -S 'del(.integrity) | walk(if type == "array" then sort_by(tojson) else . end)' "$1"; }
  [ "$(canon "$first/aevor.strata")" = "$(canon "$second/aevor.strata")" ] \
    || die "two compiles of the same db/ differ in content: the artifact is not stable, so it cannot be promoted by digest."
  same_bytes=false; cmp -s "$first/aevor.strata" "$second/aevor.strata" && same_bytes=true

  # The artifact records the server that compiled it; a release is compiled by 16.
  local compiled
  compiled="$(jq -r '.artifact.compiledWith.major' "$first/aevor.strata")"
  [ "$compiled" = "16" ] || die "the artifact was compiled by PostgreSQL '$compiled', not 16."

  # compile's output depends on the database it renders against: a database that
  # already holds the declared tables, or a login that cannot create objects in
  # it (the artifact then carries a warning), yields different bytes. A release
  # artifact is compiled against an EMPTY database the login owns, and carries
  # no warnings.
  [ "$(jq -r '.artifact.warnings | length' "$first/aevor.strata")" = 0 ] \
    || die "the artifact carries compile warnings: $(jq -c '.artifact.warnings' "$first/aevor.strata"). Compile against an empty database the login owns."

  cp "$first/aevor.strata" "$out_dir/aevor.strata"
  local digest
  digest="$(sha256sum "$out_dir/aevor.strata" | cut -d' ' -f1)"
  printf '%s  aevor.strata\n' "$digest" > "$out_dir/aevor.strata.sha256"
  jq -n --arg sha "$digest" --arg compiled "$compiled" --argjson sameBytes "$same_bytes" \
        --arg commit "$(git -C "$root" rev-parse HEAD 2>/dev/null || echo unknown)" \
        --arg tree "$(git -C "$root" rev-parse HEAD:db 2>/dev/null || echo unknown)" \
        --argjson verify "$STRATA_VERIFY_JSON" \
        '{artifact:"aevor.strata", sha256:$sha, signed:false, commit:$commit, dbTree:$tree,
          strataRelease:$verify.releaseVersion, compiledAgainst:("PostgreSQL " + $compiled), stableContentTwice:true, byteIdenticalTwice:$sameBytes}' \
    > "$out_dir/build.json"
  say "built $out_dir/aevor.strata sha256:$digest"
  echo "$digest"
}

case "${1:-}" in
  identity) identity ;;
  build) shift; build "$@" ;;
  *) die "usage: db-artifact.sh identity | build --out <dir>" ;;
esac
