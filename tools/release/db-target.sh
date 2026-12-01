#!/usr/bin/env bash
# Deploy a signed database artifact to ONE target and check it (WI-0212,
# DF-AEVOR-2026-0022). The release workflow runs this once for staging and, only
# after staging succeeded, once for production; the self-test runs the same
# script against disposable databases.
#
#   tools/release/db-target.sh deploy --env <name> --artifact <file> \
#       --public-key <pub.pem> --expect-sha256 <hex> --out <dir> \
#       [--approve-plan <plan id>]
#   tools/release/db-target.sh drift  --env <name> --artifact <file> --out <dir>
#
# The target comes from AEVOR_TARGET_PG (an Npgsql connection string) and is
# handed to Strata through STRATA_PG, never on a command line, and its values
# are redacted from everything written to --out.
#
# Strata evaluates the actual target for every step:
#   1. the file's sha256 must equal --expect-sha256 (the bytes that were signed);
#   2. `strata deploy --artifact --public-key --require-signature --json --brief`
#      WITHOUT --confirm previews the plan against the target (read-only);
#   3. exit 1 (blocked) and exit 2 (requires approval) stop here, with the
#      findings written out. Approval is never the default: it is applied only
#      when --approve-plan names the plan id printed by the stopped run, and
#      then only as Strata's own --approve. --allow-drops is never passed;
#   4. `strata deploy ... --confirm` applies the plan in one transaction;
#   5. `strata drift --artifact` compares the target to the same artifact.
#
# Exit codes of this script (the numbers 1 and 2 follow Strata's):
#   0  deployed (or already matched) and no drift
#   1  Strata BLOCKED the plan; nothing was changed
#   2  the plan REQUIRES APPROVAL and none matching was supplied; nothing changed
#   (Strata's own codes: deploy, plan and drift return only 0, 1 and 2, and a fault
#   inside Strata also returns 2 with an `error:` line; 3 is `verify --root` alone.
#   Any other status is reported as unexpected, never treated as success.)
#   3  REFUSED before any change: digest mismatch, signature rejected, unreadable
#      artifact, target unreachable or a different PostgreSQL major
#   4  the apply FAILED and ROLLED BACK; the database is unchanged
#   5  drift: the target DIFFERS from the artifact
#   6  drift: Strata COULD NOT TELL (indeterminate)
#   64 usage or configuration error
#
# Strata itself exits 2 both for "requires approval" and for "REFUSED" (a bad
# signature, an unreachable target); this script tells them apart by whether
# Strata printed "Signature verified." and a plan, and never by the number.
set -uo pipefail

die() { echo "db-target: $*" >&2; exit 64; }
say() { echo "db-target: $*" >&2; }

cmd="${1:-}"; [ -n "$cmd" ] || die "usage: db-target.sh deploy|drift ..."; shift
env_name=""; artifact=""; pubkey=""; expect=""; out=""; approve_plan=""
while [ $# -gt 0 ]; do
  case "$1" in
    --env) env_name="${2:-}"; shift 2 ;;
    --artifact) artifact="${2:-}"; shift 2 ;;
    --public-key) pubkey="${2:-}"; shift 2 ;;
    --expect-sha256) expect="${2:-}"; shift 2 ;;
    --out) out="${2:-}"; shift 2 ;;
    --approve-plan) approve_plan="${2:-}"; shift 2 ;;
    *) die "unknown argument: $1" ;;
  esac
done
[ -n "$env_name" ] && [ -n "$artifact" ] && [ -n "$out" ] || die "--env, --artifact and --out are required"
[ -f "$artifact" ] || die "no such artifact: $artifact"
[ -n "${AEVOR_TARGET_PG:-}" ] || die "AEVOR_TARGET_PG (the target connection string) is not set"
command -v strata >/dev/null && command -v jq >/dev/null || die "strata and jq are required"
mkdir -p "$out"

# ---- redaction: every value of the connection string, longest first ----------
redact_args=()
while IFS= read -r v; do
  [ "${#v}" -ge 4 ] || continue
  esc="$(printf '%s' "$v" | sed 's/[][\.*^$/|&]/\\&/g')"
  redact_args+=(-e "s/$esc/***/g")
done < <(tr ';' '\n' <<<"$AEVOR_TARGET_PG" | sed -n 's/^[^=]*=//p' | awk '{print length($0) "\t" $0}' | sort -rn | cut -f2-)
redact() { if [ "${#redact_args[@]}" -gt 0 ]; then sed "${redact_args[@]}"; else cat; fi; }

strata_t() { STRATA_PG="$AEVOR_TARGET_PG" strata "$@"; }
sha() { sha256sum "$1" | cut -d' ' -f1; }
now() { date -u +%Y-%m-%dT%H:%M:%SZ; }

actual_sha="$(sha "$artifact")"
plan_id=""; approved=false; applied=false; change_count=null; outcome="refused"; drift_state="not-run"; exit_code=3

# findings (one line per finding) and suppressed (what Strata could not compare)
findings_md() { jq -r '.findings[]? | select(.verdict != "allow") | "- [\(.verdict | ascii_upcase)] \(.detected)\n  - why: \(.rationale)\n  - next: \(.nextSafeMove)"' "$1"; }
suppressed_md() { jq -r '.suppressed[]? | "- `\(.object)` [\(.reason)]: \(.detail)"' "$1"; }

write_record() {
  local sig=false; [ "$cmd" = deploy ] && sig=true
  jq -n --arg env "$env_name" --arg actual "$actual_sha" --arg expect "$expect" --arg plan "$plan_id" \
        --arg outcome "$outcome" --arg drift "$drift_state" --arg at "$(now)" --arg code "$exit_code" \
        --arg run "${GITHUB_RUN_ID:-}" --arg attempt "${GITHUB_RUN_ATTEMPT:-}" --arg sha "${GITHUB_SHA:-}" \
        --arg repo "${GITHUB_REPOSITORY:-}" --argjson approved "$approved" --argjson applied "$applied" \
        --argjson changes "$change_count" --argjson sig "$sig" \
        '{environment:$env, artifactSha256:$actual, expectedSha256:$expect, signatureRequired:$sig, planId:$plan,
          approvalSupplied:$approved, applied:$applied, changeCount:$changes, outcome:$outcome, drift:$drift,
          scriptExit:($code|tonumber), finishedAt:$at, repository:$repo, workflowSha:$sha, runId:$run, runAttempt:$attempt}' \
    > "$out/deployment.json"
  { echo "### Database release: \`$env_name\`"; echo;
    echo "| | |"; echo "|---|---|";
    echo "| artifact sha256 | \`$actual_sha\` |"; echo "| outcome | **$outcome** |"; echo "| drift | **$drift_state** |";
    echo "| plan id | \`${plan_id:-n/a}\` |"; echo "| approval supplied | $approved |"; echo "| applied | $applied |";
    [ -f "$out/findings.md" ] && { echo; echo "#### Findings that need a decision"; cat "$out/findings.md"; }
    [ -f "$out/not-compared.md" ] && { echo; echo "#### What Strata could not compare"; cat "$out/not-compared.md"; }
    [ -f "$out/diagnostic.txt" ] && { echo; echo "#### Strata diagnostic"; echo '```'; cat "$out/diagnostic.txt"; echo '```'; }
  } > "$out/summary.md"
  [ -z "${GITHUB_STEP_SUMMARY:-}" ] || cat "$out/summary.md" >> "$GITHUB_STEP_SUMMARY"
}
finish() { exit_code="$1"; write_record; exit "$1"; }

# ---- drift --------------------------------------------------------------------
run_drift() {
  local status=0
  strata_t drift --artifact "$artifact" --json > "$out/drift.raw" 2> "$out/drift.err" || status=$?
  redact < "$out/drift.raw" > "$out/drift.out" ; redact < "$out/drift.err" > "$out/drift.err.txt"; rm -f "$out/drift.raw" "$out/drift.err"
  local json; json="$(grep -m1 '^{' "$out/drift.out" || true)"
  : > "$out/not-compared.md"
  if [ -n "$json" ]; then printf '%s\n' "$json" > "$out/drift.json"; suppressed_md "$out/drift.json" > "$out/not-compared.md"; fi
  case "$status" in
    0) drift_state="none (target matches the artifact)" ;;
    1) drift_state="DIFFERS"
       { echo "Differences (the target has what the artifact does not, or lacks what it declares):"; jq -r '.changes[]? | "  " + .' "$out/drift.json" 2>/dev/null; } > "$out/diagnostic.txt" ;;
    2) drift_state="INDETERMINATE (Strata could not tell)"
       cat "$out/drift.out" "$out/drift.err.txt" > "$out/diagnostic.txt" ;;
    *) drift_state="INDETERMINATE (strata drift exit $status)"; status=2
       cat "$out/drift.out" "$out/drift.err.txt" > "$out/diagnostic.txt" ;;
  esac
  return "$status"
}

drift_exit() { case "$1" in 0) echo 0 ;; 1) echo 5 ;; *) echo 6 ;; esac; }

if [ "$cmd" = drift ]; then
  rs=0; run_drift || rs=$?
  outcome="drift check"; finish "$(drift_exit "$rs")"
fi
[ "$cmd" = deploy ] || die "unknown command: $cmd"

[ -n "$pubkey" ] && [ -n "$expect" ] || die "deploy needs --public-key and --expect-sha256"
[ -f "$pubkey" ] || { echo "no trusted public key at $pubkey" > "$out/diagnostic.txt"; finish 3; }
openssl pkey -pubin -in "$pubkey" -noout 2>/dev/null || { echo "$pubkey is not a PEM public key" > "$out/diagnostic.txt"; finish 3; }

# 1. the bytes
if [ "$actual_sha" != "$expect" ]; then
  echo "artifact sha256 is $actual_sha; the release recorded $expect. These are not the bytes that were signed." > "$out/diagnostic.txt"
  say "REFUSED: digest mismatch"; finish 3
fi

# 2. preview against the actual target (no --confirm: read-only)
say "preview: strata deploy --artifact $(basename "$artifact") --public-key <trusted key> --require-signature --json --brief"
pstatus=0
strata_t deploy --artifact "$artifact" --public-key "$pubkey" --require-signature --json --brief > "$out/preview.raw" 2> "$out/preview.err" || pstatus=$?
redact < "$out/preview.raw" > "$out/preview.out"; redact < "$out/preview.err" > "$out/preview.err.txt"; rm -f "$out/preview.raw" "$out/preview.err"
pjson="$(grep -m1 '^{' "$out/preview.out" || true)"
verified=false; grep -qx 'Signature verified.' "$out/preview.out" && verified=true
if [ -n "$pjson" ] && $verified; then
  printf '%s\n' "$pjson" > "$out/preview.json"
  change_count="$(jq -r '.changeCount' "$out/preview.json")"
  plan_id="$(sha256sum "$out/preview.json" | cut -d' ' -f1)"
  findings_md "$out/preview.json" > "$out/findings.md"
  suppressed_md "$out/preview.json" > "$out/not-compared.md"
fi

case "$pstatus" in
  0) [ -n "$pjson" ] && $verified || { cat "$out/preview.out" "$out/preview.err.txt" > "$out/diagnostic.txt"; outcome="refused"; finish 3; } ;;
  1) outcome="BLOCKED by Strata (nothing changed)"; { [ -f "$out/findings.md" ] && cat "$out/findings.md"; cat "$out/preview.err.txt"; } > "$out/diagnostic.txt"
     say "BLOCKED: nothing was changed"; finish 1 ;;
  2) # Without --confirm Strata exits 2 for ANY plan that has changes ("Dry run only"),
     # for a plan that requires approval, and for a refusal. Read the verdict.
     verdict=""; [ -n "$pjson" ] && $verified && verdict="$(jq -r '.verdict' "$out/preview.json")"
     if [ "$verdict" = allow ] && grep -q '^Dry run only' "$out/preview.out"; then
       :   # an ALLOW plan: proceed to apply, with no approval
     elif [ "$verdict" = block ]; then
       outcome="BLOCKED by Strata (nothing changed)"; { cat "$out/findings.md"; cat "$out/preview.err.txt"; } > "$out/diagnostic.txt"
       say "BLOCKED: nothing was changed"; finish 1
     elif [ "$verdict" = requires-approval ]; then
       if [ -n "$approve_plan" ] && [ "$approve_plan" = "$plan_id" ]; then approved=true
       else
         outcome="REQUIRES APPROVAL (nothing changed)"
         { echo "Strata's gate asks a person to decide. Review the findings; if they are accepted, re-run the release with"; echo "the plan id for this environment: $plan_id"; [ -z "$approve_plan" ] || echo "(the id supplied, $approve_plan, does not match this plan)"; } > "$out/diagnostic.txt"
         say "REQUIRES APPROVAL: plan id $plan_id; nothing was changed"; finish 2
       fi
     else
       outcome="refused"; cat "$out/preview.out" "$out/preview.err.txt" > "$out/diagnostic.txt"
       say "REFUSED before any change (signature, artifact, target or version); see diagnostic"; finish 3
     fi ;;
  *) outcome="UNEXPECTED strata exit $pstatus at preview (Strata defines 0, 1 and 2); nothing was applied"
     cat "$out/preview.out" "$out/preview.err.txt" > "$out/diagnostic.txt"; finish 3 ;;
esac

# 3. apply: the same bytes, one transaction. --approve only with a matching plan id.
if [ "$change_count" = "0" ]; then
  outcome="already matches (nothing to apply)"
else
  flags=(--confirm); $approved && flags+=(--approve)
  say "apply: strata deploy --artifact $(basename "$artifact") --require-signature ${flags[*]} (approval: $($approved && echo "plan $plan_id" || echo none))"
  astatus=0
  strata_t deploy --artifact "$artifact" --public-key "$pubkey" --require-signature "${flags[@]}" > "$out/deploy.raw" 2>&1 || astatus=$?
  redact < "$out/deploy.raw" > "$out/deploy.log"; rm -f "$out/deploy.raw"
  case "$astatus" in
    0) applied=true; outcome="deployed" ;;
    2) tail -15 "$out/deploy.log" > "$out/diagnostic.txt"
       if grep -q 'the gate did not allow this plan (requires-approval)' "$out/deploy.log"; then
         outcome="REQUIRES APPROVAL (the target changed since the preview; nothing changed)"; finish 2
       fi
       outcome="refused at apply (strata exit 2; not an approval request)"; finish 3 ;;
    1) outcome="BLOCKED by Strata at apply, or FAILED and ROLLED BACK (database unchanged)"
       grep -E 'FAILED|ROLLED BACK|REFUSED|BLOCK|error' -A2 "$out/deploy.log" | head -40 > "$out/diagnostic.txt"
       [ -s "$out/diagnostic.txt" ] || tail -15 "$out/deploy.log" > "$out/diagnostic.txt"
       say "apply did not complete (strata exit 1); see deploy.log"; finish 4 ;;
    *) outcome="UNEXPECTED strata exit $astatus at apply; treat the database as unknown and inspect it"
       tail -15 "$out/deploy.log" > "$out/diagnostic.txt"; say "unexpected strata exit $astatus"; finish 4 ;;
  esac
fi

# 4. drift against the same artifact
rs=0; run_drift || rs=$?
[ "$rs" -eq 0 ] || outcome="$outcome; then drift: $drift_state"
finish "$(drift_exit "$rs")"
