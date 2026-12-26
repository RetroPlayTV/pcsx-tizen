#!/bin/sh
# Tizen TV 6.5+ cross build. Run via scripts/docker-tizen.sh (SDK inside image).
#   TIZEN_STUDIO must point at the SDK root (set by docker-tizen.sh).
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
: "${TIZEN_STUDIO:?set TIZEN_STUDIO (use scripts/docker-tizen.sh build)}"
export PKG_CONFIG_PATH="${ROOT}/cmake/tizen-stub-pkgconfig${PKG_CONFIG_PATH:+:$PKG_CONFIG_PATH}"
cmake -S "$ROOT" -B "$ROOT/_build/tizen" \
  -DCMAKE_TOOLCHAIN_FILE="$ROOT/cmake/toolchains/tizen-tv-armv7l.cmake" \
  -DTIZEN_STUDIO="$TIZEN_STUDIO" -DCMAKE_BUILD_TYPE=Release
cmake --build "$ROOT/_build/tizen"
STAGE="$ROOT/_build/tizen/tpk-stage"
if ! DESTDIR= cmake --install "$ROOT/_build/tizen" --prefix "$STAGE"; then
  # CMake cross installs may fail chrpath relink; stage artifacts manually.
  mkdir -p "$STAGE/bin" "$STAGE/lib" "$STAGE/shared"
  cp -f "$ROOT/tizen/tizen-manifest.xml" "$STAGE/"
  cp -f "$ROOT/_build/tizen/pcsxtizen" "$STAGE/bin/"
  cp -f "$ROOT/_build/tizen/core-src/libpcsx_rearmed_libretro.so" "$STAGE/lib/"
  rsync -a "$ROOT/tizen/shared/" "$STAGE/shared/" 2>/dev/null || true
fi
echo "staged: $STAGE  (next: scripts/docker-tizen.sh package)"
