#!/bin/sh
# Build tiny libpcsx_tv_stub.so with the Tizen TV ARM toolchain (docker).
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
: "${TIZEN_STUDIO:?set TIZEN_STUDIO}"
SRC="$ROOT/tizen/tv-stub/retro_dlopen_smoke.c"
OUT="$ROOT/_build/tizen/libpcsx_tv_stub.so"
SYSROOT="${TIZEN_ROOTSTRAP:-$TIZEN_STUDIO/platforms/tizen-6.5/mobile/rootstraps/mobile-6.5-device.core}"
GCC="$TIZEN_STUDIO/tools/arm-linux-gnueabi-gcc-9.2/bin/arm-linux-gnueabi-gcc"
test -x "$GCC" || { echo "missing $GCC" >&2; exit 1; }
test -f "$SRC" || { echo "missing $SRC" >&2; exit 1; }
mkdir -p "$(dirname "$OUT")"
"$GCC" --sysroot="$SYSROOT" -shared -fPIC -O2 \
	-Wl,-soname,libpcsx_tv_stub.so -Wl,--export-dynamic \
	-o "$OUT" "$SRC"
echo "stub: $OUT ($(wc -c <"$OUT") bytes)"