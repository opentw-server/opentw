#!/usr/bin/env bash
set -euo pipefail

package_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
state_dir="${OPENTW_STATE_DIR:-$package_root/data}"

mkdir -p "$state_dir"

exec "$package_root/server/OpenTW.Server" \
  --port "${OPENTW_PORT:-2002}" \
  --health-port "${OPENTW_HEALTH_PORT:-2003}" \
  --admin-port "${OPENTW_ADMIN_PORT:-2004}" \
  --state-file "${OPENTW_STATE_FILE:-$state_dir/state.json}" \
  --max-sessions "${OPENTW_MAX_SESSIONS:-1000}"
