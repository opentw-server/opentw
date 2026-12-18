#!/bin/sh
set -eu
umask 077

install_dir=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)
config=${1:?configuration file required}
state_dir=${2:?state directory required}

set -a
. "$config"
set +a
: "${OPENTW_ADMIN_PASSWORD:?initial admin password missing from service configuration}"
export DOTNET_BUNDLE_EXTRACT_BASE_DIR="$state_dir/.dotnet"

exec "$install_dir/server/OpenTW.Server" \
    --port "${OPENTW_PORT:-2002}" \
    --health-port "${OPENTW_HEALTH_PORT:-2003}" \
    --admin-port "${OPENTW_ADMIN_PORT:-2004}" \
    --admin-bind-address "${OPENTW_ADMIN_BIND_ADDRESS:-127.0.0.1}" \
    --state-file "$state_dir/state.json"
