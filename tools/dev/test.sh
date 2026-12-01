#!/usr/bin/env bash
# ./dev test [unit|browser|parity|all] [-- playwright args]
#   unit     dotnet test, with CI's guards against an empty or skipping run, plus the requirements catalogue
#   browser  npx playwright test (Chromium; includes the mock-table specs)
#   parity   the mock-versus-PostgreSQL parity spec; needs AEVOR_TEST_DATABASE and psql
#   all      unit, then browser (the default)

dev_test() {
  load_env
  local part="all"
  case "${1:-}" in unit | browser | parity | all) part="$1"; shift ;; esac
  [ "${1:-}" != "--" ] || shift

  # shellcheck source=/dev/null
  source "$DEV_ROOT/tools/dev/build.sh"
  dev_build --quiet
  cd "$DEV_ROOT"

  case "$part" in
    unit) test_unit ;;
    browser) test_browser "$@" ;;
    parity) test_parity "$@" ;;
    all) test_unit; test_browser "$@" ;;
  esac
}

test_unit() {
  say "dotnet test App.slnx -c Release --no-build (as CI)"
  local output status=0
  output="$(dotnet test App.slnx -c Release --no-build 2>&1)" || status=$?
  echo "$output"
  [ "$status" -eq 0 ] || exit "$status"
  echo "$output" | grep -qE 'Passed:[[:space:]]*[1-9]' || die "No test passed. An empty test run is not a pass."
  if echo "$output" | grep -qE 'Skipped:[[:space:]]*[1-9]'; then die "Tests were skipped. A run that skips tests is not a pass."; fi
  say "requirements catalogue is current"
  python3 tools/requirements/generate-catalog.py --check || die "requirements/av-catalog.json is stale: run python3 tools/requirements/generate-catalog.py"
  ./praxis requirements manifest check --catalog requirements/av-catalog.json --manifest requirements/av-verification-manifest.json
}

test_browser() {
  say "npx playwright test (ports: page ${AEVOR_PAGE_PORT:-4321}, host ${AEVOR_HOST_PORT:-5088}, mock host ${AEVOR_MOCK_PORT:-page+1000})"
  npx playwright test "$@"
}

test_parity() {
  [ -n "${AEVOR_TEST_DATABASE:-}" ] || die "the parity spec needs AEVOR_TEST_DATABASE (a PostgreSQL role that can create databases). It creates and drops its own."
  have psql || die "psql is required by the parity spec (postgresql-client-16)."
  have strata || die "strata is required by the parity spec (./dev db apply runs it; see .github/actions/install-strata)."
  say "mock-versus-PostgreSQL parity"
  AEVOR_PARITY=1 npx playwright test --project=parity "$@"
}
