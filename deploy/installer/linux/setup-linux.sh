#!/bin/sh
set -eu

if ! getent group opentw >/dev/null; then
    groupadd --system opentw
fi
if ! id -u opentw >/dev/null 2>&1; then
    useradd --system --gid opentw --home-dir /var/lib/opentw --no-create-home --shell /sbin/nologin opentw
fi
if [ "$(id -u opentw)" = 0 ]; then
    echo "Refusing to configure OpenTW with a root service account." >&2
    exit 1
fi
/opt/opentw/setup-storage.sh opentw /etc/opentw /var/lib/opentw
