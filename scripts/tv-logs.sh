#!/bin/sh
# Best-effort log capture from a Samsung TV via sdb (retail often returns nothing).
set -eu
TV_IP="${TV_IP:?set TV_IP (e.g. 192.0.2.10)}"
SERIAL="${TV_SERIAL:-$TV_IP:26101}"
SDB="${SDB:-$HOME/.local/bin/sdb}"
export PATH="$HOME/.local/bin:${PATH:-/usr/bin:/bin}"

APPID="${PCSXTIZEN_APPID:-org.luziberto.pcsxtizen}"

echo "=== sdb ==="
command -v sdb
sdb version 2>/dev/null || true
sdb connect "$SERIAL" 2>/dev/null || true
sdb -s "$SERIAL" get-state 2>&1 || true
echo

echo "=== launch (execute) ==="
sdb -s "$SERIAL" shell 0 execute "$APPID" 2>&1 || true
echo

echo "=== dlog (app filter) ==="
sdb -s "$SERIAL" dlog "$APPID" 2>&1 | head -50 || true
echo

echo "=== dlog (tag PcsxTizen) ==="
sdb -s "$SERIAL" dlog PcsxTizen 2>&1 | head -50 || true
echo

echo "=== dlog (last 20 lines, all) ==="
sdb -s "$SERIAL" dlog -d 20 2>&1 | head -50 || true
echo

echo "=== pull host.log (often denied on retail) ==="
OUT="${1:-/tmp/pcsx-host.log}"
rm -f "$OUT"
sdb -s "$SERIAL" pull "/opt/usr/apps/$APPID/data/host.log" "$OUT" 2>&1 || true
if [ -f "$OUT" ]; then
  echo "--- $OUT ---"
  cat "$OUT"
else
  echo "(no file; pull blocked or app never wrote log)"
fi
echo

echo "=== shell (often 'closed' on retail) ==="
sdb -s "$SERIAL" shell 0 "cat /opt/usr/apps/$APPID/data/host.log" 2>&1 | head -20 || true
echo
echo "Done. On retail QN90B, use on-screen log in the .NET host (HostDiag UI) if sdb is empty."