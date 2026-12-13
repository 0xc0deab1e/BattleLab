#!/usr/bin/env bash
# Usage: bash dev.sh [native|wasm]
set -euo pipefail
cd -- "$(dirname -- "${BASH_SOURCE[0]}")"

case "${1:-native}" in
  wasm)
    unset BATTLELAB_WORKSPACE_SERVER
    exec npm --prefix web run dev -- --host 127.0.0.1 --port 5173 --strictPort
    ;;
  native) ;;
  -h|--help)
    echo 'Usage: bash dev.sh [native|wasm] (default: native)'
    exit 0
    ;;
  *) echo 'Usage: bash dev.sh [native|wasm]' >&2; exit 2 ;;
esac

command -v dotnet >/dev/null || { echo 'dotnet is required.' >&2; exit 1; }
command -v npm >/dev/null || { echo 'npm is required.' >&2; exit 1; }

dotnet run --project src/BattleLab.Server -- \
  --BattleLab:Port 5080 \
  --BattleLab:BrowserOrigin http://127.0.0.1:5173 \
  --BattleLab:DatabasePath .local/battlelab.sqlite3 &
server_pid=$!
cleanup() {
  kill "$server_pid" 2>/dev/null || true
  wait "$server_pid" 2>/dev/null || true
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

export BATTLELAB_WORKSPACE_SERVER=http://127.0.0.1:5080
printf 'BattleLab: http://127.0.0.1:5173\n'
npm --prefix web run dev -- --host 127.0.0.1 --port 5173 --strictPort
