#!/bin/sh
# Run Tizen build/package commands inside the SDK image. Mount repo at /work.
set -eu
ROOT=$(cd "$(dirname "$0")/.." && pwd)
IMAGE="${PCSXTIZEN_DOCKER_IMAGE:-pcsxtizen-tizen-sdk:latest}"
DOCKERFILE="$ROOT/docker/Dockerfile.tizen-sdk"
RUN_USER="${PCSXTIZEN_DOCKER_USER:-1000:1000}"
if [ -f "${TIZEN_SDK_DATA:-$HOME/tizen-studio-data}/profile/profiles.xml" ]; then
  TIZEN_DATA="${TIZEN_SDK_DATA:-$HOME/tizen-studio-data}"
elif [ -f "${HOME}/.tizenstudio/profile/profiles.xml" ]; then
  TIZEN_DATA="${TIZEN_SDK_DATA:-$HOME/.tizenstudio}"
else
  TIZEN_DATA="${TIZEN_SDK_DATA:-$HOME/tizen-studio-data}"
fi
CERT_HOME="${TIZEN_CERT_HOME:-$HOME/SamsungCertificate}"
CACHE_DIR="${PCSXTIZEN_CACHE_DIR:-$ROOT/_build/docker-cache}"
NUGET_CACHE="$CACHE_DIR/nuget-packages"
DOTNET_CLI_HOME_HOST="$CACHE_DIR/dotnet-cli"
mkdir -p "$NUGET_CACHE" "$DOTNET_CLI_HOME_HOST"

ensure_image() {
  if [ "${PCSXTIZEN_FORCE_IMAGE:-0}" = 1 ]; then
    docker build -t "$IMAGE" -f "$DOCKERFILE" "$ROOT/docker"
    return
  fi
  if docker image inspect "$IMAGE" >/dev/null 2>&1; then
    return
  fi
  echo "image $IMAGE not found; building (first time — Tizen SDK download may take a while)…" >&2
  docker build -t "$IMAGE" -f "$DOCKERFILE" "$ROOT/docker"
}

docker_run() {
  _v_cert=""
  _v_home=""
  if [ -d "$CERT_HOME" ]; then
    _v_cert="-v $CERT_HOME:$CERT_HOME:ro"
  fi
  if [ -d "$TIZEN_DATA" ]; then
    _v_home="-v $TIZEN_DATA:$TIZEN_DATA"
  fi
  # shellcheck disable=SC2086
  docker run --rm --user "$RUN_USER" \
    -v "$ROOT:/work" -w /work \
    -v "$TIZEN_DATA:/home/tizen/tizen-studio-data" \
    -v "$NUGET_CACHE:/cache/nuget-packages" \
    -v "$DOTNET_CLI_HOME_HOST:/cache/dotnet-cli" \
    $_v_home \
    $_v_cert \
    -e HOME=/home/tizen \
    -e NUGET_PACKAGES=/cache/nuget-packages \
    -e DOTNET_CLI_HOME=/cache/dotnet-cli \
    -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
    -e DOTNET_NOLOGO=1 \
    -e TIZEN_STUDIO=/home/tizen/tizen-studio \
    -e TIZEN_SDK_DATA_PATH=/home/tizen/tizen-studio-data \
    "$@"
}

case "${1:-build}" in
  image)
    docker build -t "$IMAGE" -f "$DOCKERFILE" "$ROOT/docker"
    ;;
  build)
    ensure_image
    docker_run "$IMAGE" sh -c 'scripts/build-tizen.sh'
    ;;
  build-dotnet)
    ensure_image
    _rom_env=""
    if [ -n "${PCSX_BUNDLE_ROM_DIR:-}" ]; then
      case "$PCSX_BUNDLE_ROM_DIR" in
        /work/*) _rom_path="$PCSX_BUNDLE_ROM_DIR" ;;
        "$ROOT"/*) _rom_path="/work${PCSX_BUNDLE_ROM_DIR#$ROOT}" ;;
        *) _rom_path="$PCSX_BUNDLE_ROM_DIR" ;;
      esac
      _rom_env="-e PCSX_BUNDLE_ROM_DIR=$_rom_path"
    fi
    # shellcheck disable=SC2086
    docker_run $_rom_env "$IMAGE" sh -c 'test -f /work/_build/tizen/core-src/libpcsx_rearmed_libretro.so || scripts/build-tizen.sh; scripts/build-tv-stub-so.sh; scripts/build-dotnet-host.sh'
    ;;
  package)
    : "${TIZEN_SECURITY_PROFILE:?set TIZEN_SECURITY_PROFILE (security profile name)}"
    ensure_image
    docker_run -e TIZEN_SECURITY_PROFILE "$IMAGE" sh -c 'scripts/package-tpk.sh'
    ;;
  package-dotnet)
    : "${TIZEN_SECURITY_PROFILE:?set TIZEN_SECURITY_PROFILE (security profile name)}"
    test -d "$ROOT/_build/tizen/dotnet-tpk-stage/bin" || {
      echo "run scripts/build-dotnet-host.sh on the host first" >&2
      exit 1
    }
    ensure_image
    docker_run -e TIZEN_SECURITY_PROFILE "$IMAGE" sh -c 'scripts/package-dotnet-tpk.sh'
    ;;
  install)
    : "${TV_IP:?set TV_IP (e.g. 192.0.2.10)}"
    TPK="${2:-}"
    if [ -z "$TPK" ]; then
      TPK=$(find "$ROOT/_build/tizen" -name '*-arm.tpk' 2>/dev/null | head -1)
    fi
    test -n "$TPK" && test -f "$TPK" || { echo "no .tpk found; run: $0 package" >&2; exit 1; }
    ensure_image
    TPK_NAME=$(basename "$TPK")
    TPK_WORK="/work$(dirname "$TPK" | sed "s|^$ROOT||")"
    SDB_HOST="${HOME}/.local/bin/sdb-tizen"
    docker run --rm --network host --user "$RUN_USER" \
      -v "$ROOT:/work" -w /work \
      -v "$TIZEN_DATA:/home/tizen/tizen-studio-data" \
      -v "$SDB_HOST:/home/tizen/.local/bin/sdb-tizen:ro" \
      -e HOME=/home/tizen \
      -e TIZEN_STUDIO=/home/tizen/tizen-studio \
      "$IMAGE" bash -lc \
      "export PATH=/home/tizen/.local/bin:\$PATH; \
       sdb connect ${TV_IP}:26101 2>/dev/null || true; \
       /home/tizen/tizen-studio/tools/ide/bin/tizen install -n '$TPK_NAME' -s '${TV_IP}:26101' -- '$TPK_WORK'"
    ;;
  install-dotnet)
    : "${TV_IP:?set TV_IP (e.g. 192.0.2.10)}"
    TPK="${2:-${PCSX_TPK:-$ROOT/_build/tizen/org.luziberto.pcsxtizen-5.0.2-dotnet-arm.tpk}}"
    case "$TPK" in
      /*) ;;
      *) TPK="$ROOT/$TPK" ;;
    esac
    test -f "$TPK" || { echo "missing dotnet tpk; run: $0 package-dotnet" >&2; exit 1; }
    ensure_image
    TPK_NAME=$(basename "$TPK")
    TPK_WORK="/work$(dirname "$TPK" | sed "s|^$ROOT||")"
    SDB_HOST="${HOME}/.local/bin/sdb-tizen"
    docker run --rm --network host --user "$RUN_USER" \
      -v "$ROOT:/work" -w /work \
      -v "$TIZEN_DATA:/home/tizen/tizen-studio-data" \
      -v "$SDB_HOST:/home/tizen/.local/bin/sdb-tizen:ro" \
      -e HOME=/home/tizen \
      -e TIZEN_STUDIO=/home/tizen/tizen-studio \
      "$IMAGE" bash -lc \
      "export PATH=/home/tizen/.local/bin:\$PATH; \
       sdb connect ${TV_IP}:26101 2>/dev/null || true; \
       /home/tizen/tizen-studio/tools/ide/bin/tizen install -n '$TPK_NAME' -s '${TV_IP}:26101' -- '$TPK_WORK'"
    ;;
  shell)
    ensure_image
    docker run --rm -it --user "$RUN_USER" \
      -v "$ROOT:/work" -w /work \
      -v "$TIZEN_DATA:/home/tizen/tizen-studio-data" \
      -v "$NUGET_CACHE:/cache/nuget-packages" \
      -v "$DOTNET_CLI_HOME_HOST:/cache/dotnet-cli" \
      -e HOME=/home/tizen \
      -e NUGET_PACKAGES=/cache/nuget-packages \
      -e DOTNET_CLI_HOME=/cache/dotnet-cli \
      -e TIZEN_STUDIO=/home/tizen/tizen-studio \
      -e TIZEN_SDK_DATA_PATH=/home/tizen/tizen-studio-data \
      "$IMAGE" bash
    ;;
  *)
    echo "usage: $0 {image|build|build-dotnet|package|install [tpk]|package-dotnet|install-dotnet [tpk]|shell}" >&2
    echo "  PCSXTIZEN_FORCE_IMAGE=1  rebuild SDK image; PCSXTIZEN_CACHE_DIR=path  NuGet cache" >&2
    exit 2
    ;;
esac
