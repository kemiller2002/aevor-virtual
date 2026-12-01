#!/usr/bin/env bash
# ./dev build: the CI build (build-and-test.yml), step for step, with no database.
# Restores dependencies (npm ci, NuGet), builds App.slnx in Release (warnings are
# errors, Directory.Build.props), publishes the WebAssembly engine, type-checks
# the browser kernel and assembles the site ./dev run serves. It never opens a
# database connection: the schema is its own explicit command (./dev db).

dev_build() {
  load_env
  quiet=0
  [ "${1:-}" != "--quiet" ] || quiet=1
  dev_doctor_required || exit 1

  cd "$DEV_ROOT"
  say "1/5 npm dependencies (npm ci, from package-lock.json)"
  local stamp="$DEV_ROOT/node_modules/.dev-lock.sha256" lock
  lock="$(sha256_of "$DEV_ROOT/package-lock.json")"
  if [ -f "$stamp" ] && [ "$(cat "$stamp")" = "$lock" ] && [ -d node_modules/@echelon-foundry/limen ]; then
    say "    up to date"
  else
    tools/ci/retry.sh npm ci --no-audit --no-fund
    printf '%s' "$lock" > "$stamp"
  fi

  say "2/5 dotnet build App.slnx -c Release (restores NuGet; warnings are errors)"
  dotnet build App.slnx -c Release --nologo -v:q

  say "3/5 WebAssembly engine (npm run build:wasm)"
  npm run --silent build:wasm

  say "4/5 type-check the browser kernel (npm run check)"
  npm run --silent check

  say "5/5 assemble the local site (build/dev/site)"
  assemble_site

  say "build complete. No database was contacted. Next: ./dev run   or   ./dev ui mock"
}

sha256_of() {
  if have sha256sum; then sha256sum "$1" | cut -d' ' -f1; else shasum -a 256 "$1" | cut -d' ' -f1; fi
}

# The required checks only, silent when they pass.
dev_doctor_required() {
  # shellcheck source=/dev/null
  source "$DEV_ROOT/tools/dev/doctor.sh"
  local out
  if out="$(dev_doctor 2>&1)"; then return 0; fi
  echo "$out" | grep -E 'MISSING|fix:' >&2
  say "required tools are missing; ./dev doctor lists everything."
  return 1
}
