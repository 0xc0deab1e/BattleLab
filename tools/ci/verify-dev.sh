#!/usr/bin/env bash
# Exercise CLI routing without installing tools or opening a port.
set -euo pipefail

if [[ ! -f dev.sh ]]; then
  echo 'No dev.sh in the checked-out tree (not introduced or deleted).'
  exit 0
fi
bash -n dev.sh
help=$(bash dev.sh --help)
[[ $help == *native* && $help == *wasm* ]]
result=0
bash dev.sh invalid >/dev/null 2>&1 || result=$?
[[ $result == 2 ]]

tmp=$(mktemp -d)
trap 'rm -rf -- "$tmp"' EXIT
export TEST_LAUNCHER_DIR=$tmp
cat >"$tmp/npm" <<'STUB'
#!/usr/bin/env bash
set -euo pipefail
[[ "$*" == '--prefix web run dev -- --host 127.0.0.1 --port 5173 --strictPort' ]]
if [[ $TEST_LAUNCHER_MODE == wasm ]]; then
  [[ -z ${BATTLELAB_WORKSPACE_SERVER+x} ]]
else
  [[ $BATTLELAB_WORKSPACE_SERVER == http://127.0.0.1:5080 ]]
  for ((i=0; i<100; i++)); do
    [[ ! -s $TEST_LAUNCHER_DIR/server.pid ]] || break
    sleep 0.02
  done
  [[ -s $TEST_LAUNCHER_DIR/server.pid ]]
fi
STUB
cat >"$tmp/dotnet" <<'STUB'
#!/usr/bin/env bash
set -euo pipefail
[[ $TEST_LAUNCHER_MODE == native ]]
[[ "$*" == 'run --project src/BattleLab.Server -- --BattleLab:Port 5080 --BattleLab:BrowserOrigin http://127.0.0.1:5173 --BattleLab:DatabasePath .local/battlelab.sqlite3' ]]
printf '%s\n' "$$" >"$TEST_LAUNCHER_DIR/server.pid"
exec sleep 10
STUB
chmod +x "$tmp/npm" "$tmp/dotnet"
export PATH="$tmp:$PATH"
TEST_LAUNCHER_MODE=wasm BATTLELAB_WORKSPACE_SERVER=must_be_unset bash dev.sh wasm
TEST_LAUNCHER_MODE=native bash dev.sh
server_pid=$(cat "$tmp/server.pid")
! kill -0 "$server_pid" 2>/dev/null
echo 'dev.sh syntax, arguments, WASM/native routing and server cleanup verified with stubs.'
