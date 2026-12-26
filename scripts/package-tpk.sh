#!/bin/sh
# Package the staged tree as a signed TPK. Samsung CLI often fails on raw stage
# dirs ("Cannot provide a package function"); zip + re-sign works with public SDK.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
: "${TIZEN_STUDIO:?set TIZEN_STUDIO (use scripts/docker-tizen.sh package)}"
: "${TIZEN_SECURITY_PROFILE:?set TIZEN_SECURITY_PROFILE}"
STAGE="$ROOT/_build/tizen/tpk-stage"
TIZEN="$TIZEN_STUDIO/tools/ide/bin/tizen"
MANIFEST="$STAGE/tizen-manifest.xml"
PKG=$(grep -oE 'package="[^"]+"' "$MANIFEST" | head -1 | cut -d'"' -f2)
VER=$(sed -n 's/.*package="[^"]*" *version="\([^"]*\)".*/\1/p' "$MANIFEST" | head -1)
: "${PKG:=org.luziberto.pcsxtizen}"
: "${VER:=0.0.1}"
OUT="$ROOT/_build/tizen/${PKG}-${VER}-arm.tpk"
TMP="${TMPDIR:-/tmp}/pcsxtizen-unsigned-$$.tpk"

(cd "$STAGE" && zip -qr "$TMP" bin lib shared tizen-manifest.xml -x '*.md')

PKG_BASENAME="$(basename "$OUT")"
WORK="${TMPDIR:-/tmp}/pcsxtizen-resign-$$"
mkdir -p "$WORK"
cp -f "$TMP" "$WORK/$PKG_BASENAME"
rm -f "$TMP"

$TIZEN cli-config "profiles.path=${TIZEN_SDK_DATA_PATH:-$HOME/tizen-studio-data}/profile/profiles.xml" >/dev/null
$TIZEN package -t tpk -s "$TIZEN_SECURITY_PROFILE" -- "$WORK/$PKG_BASENAME"
cp -f "$WORK/$PKG_BASENAME" "$OUT"
rm -rf "$WORK"
echo "tpk: $OUT"