#!/bin/sh
# Cross-compile check with Debian arm-linux-gnueabi (NOT the Tizen toolchain).
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
cmake -S "$ROOT" -B "$ROOT/_build/armel-proxy" \
  -DCMAKE_TOOLCHAIN_FILE="$ROOT/cmake/toolchains/debian-armel-proxy.cmake" \
  -DPCSX_BUILD_APP=OFF
cmake --build "$ROOT/_build/armel-proxy"
NM=arm-linux-gnueabi-nm "$ROOT/scripts/check-core-symbols.sh" \
  "$ROOT/_build/armel-proxy/core-src/libpcsx_rearmed_libretro.so"
