#!/bin/sh
# Host CI: CMake core smoke + xUnit host logic + cover raster smoke.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
cd "$ROOT"
FAIL=0

run() {
  echo "=== $1 ==="
  if sh -c "$2"; then
    echo "OK: $1"
  else
    echo "FAIL: $1" >&2
    FAIL=1
  fi
  echo
}

run "ctest (core_symbols + core_smoke)" \
  "cmake -S . -B _build/host -DCMAKE_BUILD_TYPE=Release >/dev/null && cmake --build _build/host >/dev/null && ctest --test-dir _build/host --output-on-failure"

run "dotnet test (PcsxTizenTv.Tests)" \
  "if command -v dotnet >/dev/null 2>&1; then dotnet test tests/PcsxTizenTv.Tests/PcsxTizenTv.Tests.csproj -c Release --nologo -v q; else docker run --rm -v \"$ROOT:/work\" -w /work/tests/PcsxTizenTv.Tests mcr.microsoft.com/dotnet/sdk:8.0 dotnet test -c Release --nologo -v q; fi"

run "cover-raster smoke" \
  "PCSXTIZEN_COVER_WORK=/tmp/pcsxtizen-cover-smoke-\$USER ./scripts/test-cover-raster.sh"

if [ "$FAIL" -ne 0 ]; then
  echo "Some tests failed." >&2
  exit 1
fi
echo "All tests passed."