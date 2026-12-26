#!/bin/sh
# Build PCSX .NET TV host + stage TPK layout (host dotnet or docker-tizen.sh build-dotnet).
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
NUGET_PACKAGES="${NUGET_PACKAGES:-$ROOT/_build/docker-cache/nuget-packages}"
export NUGET_PACKAGES
mkdir -p "$NUGET_PACKAGES"
CORE="$ROOT/_build/tizen/core-src/libpcsx_rearmed_libretro.so"
STUB="$ROOT/_build/tizen/libpcsx_tv_stub.so"
STAGE="$ROOT/_build/tizen/dotnet-tpk-stage"
PROJ="$ROOT/tizen/dotnet-host/PcsxTizenTv.csproj"

command -v dotnet >/dev/null 2>&1 || {
  echo "dotnet SDK not found; use: scripts/docker-tizen.sh build-dotnet" >&2
  exit 1
}

if [ ! -f "$CORE" ]; then
  echo "missing core .so; run: scripts/docker-tizen.sh build" >&2
  exit 1
fi
if [ ! -f "$STUB" ]; then
  echo "missing stub .so; run: scripts/build-tv-stub-so.sh" >&2
  exit 1
fi

dotnet restore "$PROJ"
dotnet build "$PROJ" -c Release --no-restore

OUT_DIR=$(find "$ROOT/tizen/dotnet-host/bin/Release" -maxdepth 1 -type d -name 'tizen*' 2>/dev/null | head -1)
if [ -z "$OUT_DIR" ] || [ ! -d "$OUT_DIR" ]; then
  echo "dotnet output not found under tizen/dotnet-host/bin/Release/" >&2
  exit 1
fi

rm -rf "$STAGE"
mkdir -p "$STAGE/bin" "$STAGE/lib" "$STAGE/shared/res"
BIN_DIR="$OUT_DIR"
if [ -d "$OUT_DIR/tpkroot/bin" ]; then
  BIN_DIR="$OUT_DIR/tpkroot/bin"
fi
for f in PcsxTizenTv.dll PcsxTizenTv.deps.json; do
  if [ -f "$BIN_DIR/$f" ]; then
    src="$BIN_DIR/$f"
  elif [ -f "$OUT_DIR/$f" ]; then
    src="$OUT_DIR/$f"
  else
    echo "missing $f in $BIN_DIR or $OUT_DIR" >&2
    exit 1
  fi
  cp -f "$src" "$STAGE/bin/"
done
for dll in "$BIN_DIR"/*.dll; do
  [ -f "$dll" ] || continue
  case "$(basename "$dll")" in
    Tizen.*) continue ;;
  esac
  cp -f "$dll" "$STAGE/bin/"
done
cp -f "$STUB" "$STAGE/lib/"
cp -f "$CORE" "$STAGE/lib/"
find "$OUT_DIR" -path '*/runtimes/*/native/*.so' -exec cp -f {} "$STAGE/lib/" \; 2>/dev/null || true
MANIFEST="$ROOT/tizen/dotnet-host/tizen-manifest.xml"
cp -f "$MANIFEST" "$STAGE/tizen-manifest.xml"
cp -R "$ROOT/tizen/shared/res/." "$STAGE/shared/res/"
if [ -n "${PCSX_BUNDLE_ROM_DIR:-}" ]; then
  mkdir -p "$STAGE/shared/games"
  for pat in '*.cue' '*.CUE' '*.bin' '*.BIN' '*.chd' '*.CHD' '*.png' '*.PNG' '*.jpg' '*.JPG' '*.jpeg' '*.JPEG'; do
    for f in "$PCSX_BUNDLE_ROM_DIR"/$pat; do
      [ -f "$f" ] || continue
      cp -f "$f" "$STAGE/shared/games/"
    done
  done
  for cue in "$PCSX_BUNDLE_ROM_DIR"/*.cue "$PCSX_BUNDLE_ROM_DIR"/*.CUE; do
    [ -f "$cue" ] || continue
    base="${cue%.*}"
    stem=$(basename "$base")
    if [ -f "$PCSX_BUNDLE_ROM_DIR/front.png" ] && [ ! -f "$PCSX_BUNDLE_ROM_DIR/${stem}.png" ]; then
      cp -f "$PCSX_BUNDLE_ROM_DIR/front.png" "$STAGE/shared/games/${stem}.png"
    fi
    if [ -f "$PCSX_BUNDLE_ROM_DIR/front.jpg" ] && [ ! -f "$PCSX_BUNDLE_ROM_DIR/${stem}.jpg" ]; then
      cp -f "$PCSX_BUNDLE_ROM_DIR/front.jpg" "$STAGE/shared/games/${stem}.jpg"
    fi
  done
  echo "bundled ROM(s) from $PCSX_BUNDLE_ROM_DIR -> shared/games/"
fi
echo "staged: $STAGE  (next: TIZEN_SECURITY_PROFILE=qn90b scripts/docker-tizen.sh package-dotnet)"
