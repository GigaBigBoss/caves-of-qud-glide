#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
ENABLE=0
if [ "${1:-}" = "--enable" ]; then ENABLE=1; shift; fi
SAVE="${QUD_SAVE:-$HOME/Library/Application Support/Freehold Games/CavesOfQud}"
DEST_ROOT="${1:-$SAVE/Mods}"
DEST="$DEST_ROOT/QudGlide"
if pgrep -f 'CoQ.app/Contents/MacOS' >/dev/null; then
  echo "Caves of Qud is running; quit it first so the mod is recompiled on next launch."
  exit 1
fi
mkdir -p "$DEST_ROOT"
if [ -d "$DEST" ]; then
  BACKUP="$(pwd)/backups/QudGlide-previous"
  mkdir -p "$(pwd)/backups"
  rm -rf "$BACKUP"
  mv "$DEST" "$BACKUP"
  echo "previous install kept at $BACKUP (outside Mods, so the game won't load it)"
fi
for stray in "$DEST_ROOT"/QudGlide.*; do
  [ -e "$stray" ] && echo "WARNING: $stray is in the Mods folder and would load as a second copy"
done
mkdir -p "$DEST"
rsync -a --exclude '.*' mod/QudGlide/ "$DEST/"
echo "installed to $DEST"
find "$DEST" -type f | sed "s|$DEST/|  |"
if [ "$ENABLE" = 1 ]; then
  mkdir -p "$SAVE/Local"
  python3 - "$SAVE/Local/PlayerOptions.json" <<'PY'
import json, os, sys
p = sys.argv[1]
d = {}
if os.path.exists(p):
    with open(p) as f:
        d = json.load(f)
d["OptionEnableMods"] = "Yes"
d["OptionAllowCSMods"] = "Yes"
with open(p, "w") as f:
    json.dump(d, f, indent=0)
print("set OptionEnableMods=Yes, OptionAllowCSMods=Yes in", p)
PY
  exit 0
fi
echo
echo "In game: Options > Mods: enable mods and 'Allow scripting mods', then restart."
echo "Settings appear under Options > Smooth Movement."
