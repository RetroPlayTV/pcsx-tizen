#!/bin/sh
# Prefer host sdb extracted from the SDK image (persistent server for tizen-cert).
SDB_HOST="${HOME}/.local/bin/sdb-tizen"
if [ -x "$SDB_HOST" ]; then
  exec "$SDB_HOST" "$@"
fi
exec docker run --rm --network host --user "${PCSXTIZEN_DOCKER_USER:-1000:1000}" \
  -e HOME=/home/tizen \
  pcsxtizen-tizen-sdk:latest \
  /home/tizen/tizen-studio/tools/sdb "$@"