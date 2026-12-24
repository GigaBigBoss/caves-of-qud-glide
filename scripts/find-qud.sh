#!/bin/bash
set -euo pipefail
ROOT="$HOME/Library/Application Support/Steam/steamapps/common/Caves of Qud"
case "${1:-root}" in
  root) echo "$ROOT" ;;
  managed)
    d="$(find "$ROOT" -type f -name Assembly-CSharp.dll -path '*Managed*' 2>/dev/null | head -1)"
    [ -n "$d" ] && dirname "$d" || exit 1 ;;
  installed)
    grep -q '"StateFlags"[[:space:]]*"4"' "$HOME/Library/Application Support/Steam/steamapps/appmanifest_333640.acf" ;;
esac
