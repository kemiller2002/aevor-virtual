#!/usr/bin/env bash
# Starts the built host from deploy/out (or AEVOR_DEPLOY_OUT). The host itself
# refuses to start, naming each missing setting, unless AEVOR__DATABASE is set
# (and AEVOR__RESEARCH__EXPORTSALT is 16+ characters when research export is
# on); this script adds no checks of its own.
# shellcheck source=lib.sh
source "$(dirname "${BASH_SOURCE[0]}")/lib.sh"
out="${AEVOR_DEPLOY_OUT:-$DEPLOY_DIR/out}"
[ -f "$out/server/Aevor.Server.dll" ] || die "no build at the output directory; run deploy/build.sh first"
export AEVOR__SITE__ROOT="${AEVOR__SITE__ROOT:-$out/site}"
export ASPNETCORE_URLS="${ASPNETCORE_URLS:-http://127.0.0.1:5088}"
exec dotnet "$out/server/Aevor.Server.dll"
