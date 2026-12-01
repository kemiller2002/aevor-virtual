#!/usr/bin/env bash
# Builds the host and the static client into deploy/out (AV-079, WI-0062).
#
#   deploy/build.sh        output: AEVOR_DEPLOY_OUT (default deploy/out)
#
# Reproducible: the SDK is pinned by global.json, NuGet by
# Directory.Packages.props, npm by package-lock.json (npm ci), and .NET builds
# are deterministic. The output holds
#   server/   framework-dependent host (needs the .NET runtime of global.json)
#   site/     the page served beside /api by the host, same origin, no CORS
#   db/       the declared schema (Strata project) and data steps migrate.sh applies
#   .echelon/strata.json   the pinned Strata release, checked before any migration
#   MANIFEST.sha256   every file's hash; equal manifests mean equal builds
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"

out="${AEVOR_DEPLOY_OUT:-$DEPLOY_DIR/out}"
cd "$REPO_DIR"
rm -rf "$out"
mkdir -p "$out"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

dotnet publish src/Aevor.Server/Aevor.Server.fsproj -c Release -o "$out/server" -p:ContinuousIntegrationBuild=true -v:q -nologo
dotnet publish src/kernel/wasm/Aevor.Wasm.csproj -c Release -o "$work/wasm" -p:ContinuousIntegrationBuild=true -v:q -nologo
tools/ci/retry.sh npm ci --no-audit --no-fund --ignore-scripts

site="$out/site"
mkdir -p "$site/src" "$site/build/wasm/wwwroot" "$site/node_modules/@echelon-foundry"
cp -R src/kernel "$site/src/kernel"
rm -rf "$site/src/kernel/wasm" "$site/src/kernel/bootstrap.ts"
cp -R "$work/wasm/wwwroot/_framework" "$site/build/wasm/wwwroot/_framework"
cp -R node_modules/@echelon-foundry/design-system node_modules/@echelon-foundry/print-components "$site/node_modules/@echelon-foundry/"
mkdir -p "$site/node_modules/@echelon-foundry/limen"
cp -R node_modules/@echelon-foundry/limen/dist node_modules/@echelon-foundry/limen/package.json "$site/node_modules/@echelon-foundry/limen/"
cat > "$site/index.html" <<'HTML'
<!doctype html>
<meta charset="utf-8">
<meta http-equiv="refresh" content="0; url=src/kernel/index.html">
<title>Aevor Virtual</title>
<a href="src/kernel/index.html">Open Aevor Virtual</a>
HTML

cp -R db "$out/db"
mkdir -p "$out/.echelon" && cp .echelon/strata.json "$out/.echelon/strata.json"   # migrate.sh checks the installed strata against it
git rev-parse HEAD > "$out/VERSION" 2>/dev/null || echo unknown > "$out/VERSION"
(cd "$out" && find . -type f ! -name MANIFEST.sha256 ! -name VERSION -print0 | LC_ALL=C sort -z | xargs -0 sha256sum > MANIFEST.sha256)
say "built $(wc -l < "$out/MANIFEST.sha256") files; manifest digest $(sha "$out/MANIFEST.sha256")"
