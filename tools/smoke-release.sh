#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
runtime_id="${1:-osx-arm64}"
artifact_root="${2:-$repo_root/artifacts/release}"
source "$repo_root/tools/release-settings.sh"

if [[ ! -x "$package_dir/server/OpenTW.Server" ||
      ! -x "$package_dir/admin/OpenTW.Admin" ]]; then
  "$repo_root/tools/publish-release.sh" "$runtime_id" "$artifact_root"
fi

temporary_base="${TMPDIR:-/tmp}"
temporary_root="$(mktemp -d "${temporary_base%/}/opentw-release-smoke.XXXXXX")"
state_path="$temporary_root/state.json"
server_log="$temporary_root/server.log"
server_pid=""
admin_token="opentw-release-smoke-token"

cleanup() {
  if [[ -n "$server_pid" ]] && kill -0 "$server_pid" 2>/dev/null; then
    kill -TERM "$server_pid" 2>/dev/null || true
    wait "$server_pid" 2>/dev/null || true
  fi
  rm -rf "$temporary_root"
}
trap cleanup EXIT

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
admin_port="$(reserve_port)"

"$package_dir/admin/OpenTW.Admin" create \
  --state-file "$state_path" \
  --key A \
  --name "Release Smoke" \
  --sectors 64 \
  --seed 20260729

OPENTW_ADMIN_TOKEN="$admin_token" "$package_dir/server/OpenTW.Server" \
  --shutdown-delay-seconds 0 \
  --port "$game_port" \
  --health-port "$health_port" \
  --admin-port "$admin_port" \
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
  if curl --silent --fail "http://127.0.0.1:$admin_port/" \
    >"$temporary_root/admin.html"; then
    break
  fi
  if ! kill -0 "$server_pid" 2>/dev/null; then
    cat "$server_log" >&2
    exit 1
  fi
  sleep 0.05
done
grep -q "OpenTW Admin" "$temporary_root/admin.html"
curl --silent --fail \
  --header "Authorization: Bearer $admin_token" \
  "http://127.0.0.1:$admin_port/admin/api/games" \
  >"$temporary_root/games.json"
grep -q '"key":"A"' "$temporary_root/games.json"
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

kill -TERM "$server_pid"
wait "$server_pid"
server_pid=""
grep -q "All client sessions stopped." "$server_log"

"$package_dir/admin/OpenTW.Admin" validate \
  --state-file "$state_path" \
  >"$temporary_root/validate.txt"
grep -q "^primary valid: $state_path$" "$temporary_root/validate.txt"

manual_backup="$temporary_root/manual-backup.json"
"$package_dir/admin/OpenTW.Admin" backup \
  --state-file "$state_path" \
  --output "$manual_backup" \
  >"$temporary_root/backup.txt"
test -s "$manual_backup"
test -s "$state_path.bak"

printf '{corrupt-primary\n' >"$state_path"
"$package_dir/admin/OpenTW.Admin" restore-backup \
  --state-file "$state_path" \
  >"$temporary_root/restore.txt"
grep -q "Restored automatic backup" "$temporary_root/restore.txt"
archive_path="$(sed -n \
  "s/^Archived previous primary to '\\(.*\\)'.$/\\1/p" \
  "$temporary_root/restore.txt")"
test -s "$archive_path"
"$package_dir/admin/OpenTW.Admin" validate \
  --state-file "$state_path" \
  >"$temporary_root/restored-validate.txt"
grep -q "^primary valid: $state_path$" "$temporary_root/restored-validate.txt"

rm -f "$temporary_root/health.json"
OPENTW_ADMIN_TOKEN="$admin_token" "$package_dir/server/OpenTW.Server" \
  --shutdown-delay-seconds 0 \
  --port "$game_port" \
  --health-port "$health_port" \
  --admin-port "$admin_port" \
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
rm -f "$temporary_root/admin.html"
for _ in {1..100}; do
  if curl --silent --fail "http://127.0.0.1:$admin_port/" \
    >"$temporary_root/admin.html"; then
    break
  fi
  if ! kill -0 "$server_pid" 2>/dev/null; then
    cat "$server_log" >&2
    exit 1
  fi
  sleep 0.05
done
grep -q "OpenTW Admin" "$temporary_root/admin.html"
grep -q "State loaded from" "$server_log"
kill -TERM "$server_pid"
wait "$server_pid"
server_pid=""
grep -q "All client sessions stopped." "$server_log"


(
  cd "$package_dir"
  shasum -a 256 -c SHA256SUMS >/dev/null
)

echo "PASS release-package self-contained-start-health-admin-tcp-stop-validate-backup-restore"
