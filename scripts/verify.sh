#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
NICE="nice -n 15"

echo "== compat build (netstandard2.0, C# 7.3, warnings as errors)"
$NICE dotnet build build/Compat -v q -nologo | grep -E 'Warn|Error|error' || true

echo "== tests"
$NICE dotnet build tests -v q -nologo | grep -E ' error |rror\(s\)' || true
$NICE dotnet run --project tests --no-build -- test | grep -Ev '^PASS'

echo "== scenario report"
$NICE dotnet run --project tests --no-build -- report 1

MANAGED="$(scripts/find-qud.sh managed 2>/dev/null || true)"
if [ -z "$MANAGED" ]; then
  echo "== game checks: skipped (Caves of Qud not installed)"
  exit 0
fi

echo "== compile mod source with the game's own compiler (Roslyn 3.11, default language)"
$NICE dotnet build tools/GameCompile -v q -nologo | grep -E ' error ' || true
$NICE dotnet tools/GameCompile/bin/Debug/net11.0/GameCompile.dll mod/QudGlide "$MANAGED"

echo "== no Harmony usage (Harmony cannot patch on Apple Silicon: mprotect EACCES)"
if grep -rlE 'HarmonyLib|HarmonyPatch' mod/QudGlide; then
  echo "FAILED: mod uses Harmony"
  exit 1
fi
echo "OK"
