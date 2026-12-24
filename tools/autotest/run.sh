#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/../.."
SB="$(pwd)/sandbox"
APP="$HOME/Library/Application Support/Steam/steamapps/common/Caves of Qud/CoQ.app"
MATCH='CoQ.app/Contents/MacOS/CoQ -SAVEPATH .*qud-glide/sandbox'
if pgrep -f "$MATCH" >/dev/null; then
  echo "A sandbox test copy is already running."
  exit 1
fi
rm -rf "$SB"
mkdir -p "$SB/Mods" "$SB/Local"
rsync -a --exclude '.*' mod/QudGlide/ "$SB/Mods/QudGlide/"
rsync -a --exclude '.*' tools/autotest/QudGlideAutotest/ "$SB/Mods/QudGlideAutotest/"
touch "$SB/qudglide-autotest.flag"
if [ "${NIGHT:-0}" = 1 ]; then touch "$SB/qudglide-autotest-night.flag"; fi
if [ "${SHORT:-0}" = 1 ]; then touch "$SB/qudglide-autotest-short.flag"; fi
if [ "${SMOKE:-0}" = 1 ] || [ "${SHORT:-0}" = 1 ]; then touch "$SB/qudglide-autotest-smoke.flag"; fi
if [ "${NOPROBE:-0}" = 1 ]; then touch "$SB/qudglide-autotest-noprobe.flag"; fi
cat > "$SB/Local/PlayerOptions.json" <<JSON
{
"OptionEnableMods":"Yes",
"OptionAllowCSMods":"Yes",
"OptionQudGlideTelemetry":"${TELEMETRY:-Yes}",
"OptionShowQuickstart":"Yes",
"OptionShowAdvancedOptions":"Yes",
"OptionMasterVolume":"0",
"OptionDisplayFramerate":"60",
"OptionDisplayFullscreen":"No"$( [ "${MOD_OFF:-0}" = 1 ] && printf ',\n"OptionQudGlideEnabled":"No"' )$( [ "${FX_OFF:-0}" = 1 ] && printf ',\n"OptionQudGlideFog":"No",\n"OptionQudGlideZone":"Off",\n"OptionQudGlideFacing":"No"' )
}
JSON
LOG="$SB/Player.log"
echo "sandbox: $SB"
open -g -n -a "$APP" --args -SAVEPATH "$SB" STEAM:NO -logFile "$LOG" -screen-fullscreen 0 -window-mode windowed -screen-width 960 -screen-height 600
PID=
for i in $(seq 1 40); do
  sleep 0.5
  PID=$(pgrep -f "$MATCH" | head -1 || true)
  if [ -n "$PID" ]; then break; fi
done
if [ -z "$PID" ]; then echo "sandbox copy did not start"; exit 1; fi
osascript -e 'tell application "System Events" to set visible of (first process whose unix id is '"$PID"') to false' >/dev/null 2>&1 && echo "window hidden" || echo "could not hide window"
nohup "$(pwd)/tools/autotest/keep-hidden.sh" "$PID" >/dev/null 2>&1 &
echo "pid $PID; log: $LOG"
