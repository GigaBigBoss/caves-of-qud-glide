#!/bin/bash
pid="$1"
[ -n "$pid" ] || exit 1
while kill -0 "$pid" 2>/dev/null; do
  osascript -e 'tell application "System Events" to set visible of (first process whose unix id is '"$pid"') to false' >/dev/null 2>&1
  sleep 1
done
