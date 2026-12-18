#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 3 ]]; then
  echo "Usage: $0 BASELINE_PACKAGE CANDIDATE_PACKAGE SOURCE_STATE" >&2
  exit 2
fi

baseline_package="$(cd "$1" && pwd)"
candidate_package="$(cd "$2" && pwd)"
source_state="$(cd "$(dirname "$3")" && pwd)/$(basename "$3")"

for package_dir in "$baseline_package" "$candidate_package"; do
  test -x "$package_dir/server/OpenTW.Server"
  test -x "$package_dir/admin/OpenTW.Admin"
  (
    cd "$package_dir"
    shasum -a 256 -c SHA256SUMS >/dev/null
  )
done
test -s "$source_state"

temporary_base="${TMPDIR:-/tmp}"
temporary_root="$(mktemp -d "${temporary_base%/}/opentw-upgrade-smoke.XXXXXX")"
state_path="$temporary_root/state.json"
server_log="$temporary_root/server.log"
current_link="$temporary_root/current"
server_pid=""

cleanup() {
  if [[ -n "$server_pid" ]] && kill -0 "$server_pid" 2>/dev/null; then
    kill -TERM "$server_pid" 2>/dev/null || true
    wait "$server_pid" 2>/dev/null || true
  fi
  rm -rf "$temporary_root"
}
trap cleanup EXIT

cp "$source_state" "$state_path"
if [[ -s "$source_state.bak" ]]; then
  cp "$source_state.bak" "$state_path.bak"
fi

reserve_port() {
  node -e '
    const net = require("node:net");
    const server = net.createServer();
    server.listen(0, "127.0.0.1", () => {
      process.stdout.write(String(server.address().port));
      server.close();
    });
  '
}

game_port="$(reserve_port)"
health_port="$(reserve_port)"

switch_release() {
  local target="$1"
  ln -s "$target" "$temporary_root/current.next"
  mv -fh "$temporary_root/current.next" "$current_link"
}

verify_tcp_greeting() {
  node - "$game_port" <<'NODE'
const net = require("node:net");
const port = Number.parseInt(process.argv[2], 10);
const socket = net.createConnection({ host: "127.0.0.1", port });
let data = "";
const timeout = setTimeout(() => {
  socket.destroy(new Error("Timed out waiting for OpenTW greeting."));
}, 5000);
socket.on("data", chunk => {
  data += chunk.toString("latin1");
  if (data.includes("Please enter your name")) {
    clearTimeout(timeout);
    socket.end();
  }
});
socket.on("error", error => {
  clearTimeout(timeout);
  process.stderr.write(`${error.stack}\n`);
  process.exitCode = 1;
});
socket.on("close", () => {
  if (!data.includes("Please enter your name")) {
    process.exitCode = 1;
  }
});
NODE
}

start_and_verify() {
  rm -f "$temporary_root/health.json"
  "$current_link/server/OpenTW.Server" \
    --shutdown-delay-seconds 0 \
    --port "$game_port" \
    --health-port "$health_port" \
    --state-file "$state_path" \
    >"$server_log" 2>&1 &
  server_pid=$!

  for _ in {1..100}; do
    if curl --silent --fail \
      "http://127.0.0.1:$health_port/healthz" \
      >"$temporary_root/health.json"; then
      break
    fi
    if ! kill -0 "$server_pid" 2>/dev/null; then
      cat "$server_log" >&2
      exit 1
    fi
    sleep 0.05
  done

  grep -q '"status":"ok"' "$temporary_root/health.json"
  for _ in {1..100}; do
    if grep -q "State loaded from" "$server_log"; then
      break
    fi
    if ! kill -0 "$server_pid" 2>/dev/null; then
      break
    fi
    sleep 0.05
  done
  if ! grep -Fq "State loaded from $state_path" "$server_log"; then
    cat "$server_log" >&2
    return 1
  fi
  verify_tcp_greeting
}

stop_and_verify() {
  kill -TERM "$server_pid"
  wait "$server_pid"
  server_pid=""
  grep -q "All client sessions stopped." "$server_log"
}

switch_release "$baseline_package"
"$current_link/admin/OpenTW.Admin" validate \
  --state-file "$state_path" \
  >"$temporary_root/baseline-validate.txt"
grep -q "^primary valid: $state_path$" \
  "$temporary_root/baseline-validate.txt"
start_and_verify
stop_and_verify

preupgrade_backup="$temporary_root/preupgrade.json"
"$current_link/admin/OpenTW.Admin" backup \
  --state-file "$state_path" \
  --output "$preupgrade_backup" \
  >"$temporary_root/preupgrade-backup.txt"
test -s "$preupgrade_backup"
for suffix in .admin.json .admin-files .admin-backups; do
  if [[ -e "$state_path$suffix" ]]; then
    cp -R "$state_path$suffix" "$preupgrade_backup$suffix"
  fi
done

switch_release "$candidate_package"
"$current_link/admin/OpenTW.Admin" validate \
  --state-file "$state_path" \
  >"$temporary_root/candidate-validate.txt"
grep -q "^primary valid: $state_path$" \
  "$temporary_root/candidate-validate.txt"
start_and_verify
stop_and_verify

switch_release "$baseline_package"
# Preserve the filename inside a fresh directory and restore the paired files.
# A successful old-binary parse does not prove rollback of gameplay state.
state_path="$temporary_root/rollback/state.json"
mkdir -p "$(dirname "$state_path")"
cp "$preupgrade_backup" "$state_path"
for suffix in .admin.json .admin-files .admin-backups; do
  if [[ -e "$preupgrade_backup$suffix" ]]; then
    cp -R "$preupgrade_backup$suffix" "$state_path$suffix"
  fi
done
"$current_link/admin/OpenTW.Admin" validate \
  --state-file "$state_path" \
  >"$temporary_root/rollback-validate.txt"
grep -q "^primary valid: $state_path$" \
  "$temporary_root/rollback-validate.txt"
start_and_verify
stop_and_verify

echo "PASS release-upgrade-rollback baseline-candidate-baseline restored-preupgrade-state"
