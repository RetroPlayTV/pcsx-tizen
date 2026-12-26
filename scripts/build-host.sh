#!/bin/sh
# Host (x86_64 Linux) build of the core + smoke test. Not a Tizen build.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
cmake -S "$ROOT" -B "$ROOT/_build/host" -DCMAKE_BUILD_TYPE=Release
cmake --build "$ROOT/_build/host"
ctest --test-dir "$ROOT/_build/host" --output-on-failure
