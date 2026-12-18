#!/bin/sh
set -eu
umask 077

account=$1
config_dir=$2
state_dir=$3
install -d -m 0750 -o root -g "$account" "$config_dir"
install -d -m 0700 -o "$account" -g "$account" "$state_dir"
config="$config_dir/opentw.env"
if [ ! -e "$config" ]; then
    password=$(od -An -v -tx1 -N24 /dev/urandom | tr -d '[:space:]')
    [ "${#password}" -eq 48 ]
    stage=$(mktemp "$config_dir/.opentw.env.XXXXXX")
    trap 'rm -f "$stage"' EXIT
    printf '%s\n' \
        'OPENTW_PORT=2002' \
        'OPENTW_HEALTH_PORT=2003' \
        'OPENTW_ADMIN_PORT=2004' \
        'OPENTW_ADMIN_BIND_ADDRESS=127.0.0.1' \
        'OPENTW_ADMIN_USER=admin' \
        "OPENTW_ADMIN_PASSWORD=$password" >"$stage"
    chown "root:$account" "$stage"
    chmod 0640 "$stage"
    mv "$stage" "$config"
fi
