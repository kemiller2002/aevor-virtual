#!/bin/sh
# Compiles the Aevor Forma brand manifest (brand/aevor.brand.json) with the
# BrandCompiler that ships in the installed Forma package, so the CSS is
# Forma's own output and is never hand-written. Compilation fails when a
# required contrast pair is below target (AV-084, AV-098).
#
#   brand/compile.sh           regenerate src/kernel/brand/
#   brand/compile.sh --check   fail if src/kernel/brand/ is not current (CI)
set -eu
root="$(cd "$(dirname "$0")/.." && pwd)"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
out="$work/out"
# Built outside the repository so this repository's warnings-as-errors policy
# does not apply to Forma's own compiler source.
cp -r "$root/node_modules/@echelon-foundry/design-system/tools/BrandCompiler" "$work/compiler"
dotnet run --project "$work/compiler/BrandCompiler.fsproj" -- "$root/brand" "$out" >/dev/null
# Forma selects an explicit theme with data-forma-theme, which a Limen binding
# can set but never remove, so "follow the system" could not be restored. The
# page binds data-aevor-theme instead: "system" leaves Forma's own
# prefers-color-scheme rule in charge, and "light" and "dark" re-emit the very
# same compiled declarations under that attribute.
python3 - "$out/aevor.css" "$out/aevor-theme.css" <<'PY'
import re, sys
css = open(sys.argv[1]).read()
blocks = []
for theme in ("light", "dark"):
    m = re.search(r'\[data-forma-theme="%s"\] \[data-forma-brand="aevor"\][^{]*\{(.*?)\n\}' % theme, css, re.S)
    blocks.append('[data-aevor-theme="%s"][data-forma-brand="aevor"] {%s\n}\n' % (theme, m.group(1)))
open(sys.argv[2], "w").write("/* Generated from aevor.css by brand/compile.sh. Do not edit directly. */\n" + "".join(blocks))
PY

if [ "${1:-}" = "--check" ]; then
  diff -r "$out" "$root/src/kernel/brand" && echo "src/kernel/brand/ is current."
else
  rm -rf "$root/src/kernel/brand"; mkdir -p "$root/src/kernel/brand"; cp "$out"/* "$root/src/kernel/brand/"
  echo "Wrote src/kernel/brand/."
fi
