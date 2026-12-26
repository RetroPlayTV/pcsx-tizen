#!/bin/sh
# Package dotnet-tpk-stage (zip + tizen sign). Same workaround as package-tpk.sh.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
: "${TIZEN_STUDIO:?set TIZEN_STUDIO (use scripts/docker-tizen.sh package-dotnet)}"
: "${TIZEN_SECURITY_PROFILE:?set TIZEN_SECURITY_PROFILE}"
STAGE="$ROOT/_build/tizen/dotnet-tpk-stage"
TIZEN="$TIZEN_STUDIO/tools/ide/bin/tizen"
MANIFEST="$STAGE/tizen-manifest.xml"
test -f "$MANIFEST" || { echo "run scripts/build-dotnet-host.sh first" >&2; exit 1; }

PKG=$(grep -oE 'package="[^"]+"' "$MANIFEST" | head -1 | cut -d'"' -f2)
VER=$(sed -n 's/.*package="[^"]*" *version="\([^"]*\)".*/\1/p' "$MANIFEST" | head -1)
: "${PKG:=org.luziberto.pcsxtizen}"
: "${VER:=5.0.2}"
OUT="$ROOT/_build/tizen/${PKG}-${VER}-dotnet-arm.tpk"
TMP="${TMPDIR:-/tmp}/pcsxtizen-dotnet-unsigned-$$.tpk"

(cd "$STAGE" && zip -qr "$TMP" bin lib shared tizen-manifest.xml -x '*.md' -x '*.pdb' -x '*.tpk' -x 'bin/tpkroot/*' -x 'bin/publish/*' -x 'shared/res/*.md')

PKG_BASENAME="$(basename "$OUT")"
WORK="${TMPDIR:-/tmp}/pcsxtizen-dotnet-resign-$$"
mkdir -p "$WORK"
cp -f "$TMP" "$WORK/$PKG_BASENAME"
rm -f "$TMP"

$TIZEN cli-config "profiles.path=${TIZEN_SDK_DATA_PATH:-$HOME/tizen-studio-data}/profile/profiles.xml" >/dev/null
$TIZEN package -t tpk -s "$TIZEN_SECURITY_PROFILE" -- "$WORK/$PKG_BASENAME"
cp -f "$WORK/$PKG_BASENAME" "$OUT"
rm -rf "$WORK"
echo "tpk: $OUT"