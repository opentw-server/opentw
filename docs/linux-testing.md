# OpenTW Linux x64 Test Package

This package is self-contained. It does not require a system-wide .NET
installation.

## Requirements

- 64-bit x86 Linux using glibc (for example Ubuntu, Debian, Fedora, or Rocky)
- `unzip` to extract the shared archive
- A Telnet-capable client for gameplay

## Start

Extract the ZIP, enter the extracted directory, and run:

```bash
chmod +x server/OpenTW.Server admin/OpenTW.Admin deploy/linux/start-opentw.sh
./deploy/linux/start-opentw.sh
```

The default listeners are:

- Gameplay: TCP `2002` on all interfaces
- Health: HTTP `2003` on loopback
- Web administration: HTTP `2004` on IPv4 loopback by default; use an explicit
  `--admin-bind-address` only when a non-loopback listener is intended
- Mutable state: `data/state.json` inside the extracted package

Connect a game client to `<linux-host>:2002`.

Open the web UI from another computer at `http://<linux-host>:2004/`. Restrict
the public admin listener with the host firewall or a reverse proxy. For private
testing, an SSH tunnel can still be used:

```bash
ssh -L 2004:127.0.0.1:2004 user@linux-host
```

Then browse to `http://127.0.0.1:2004/` on the local computer.

### TLS certificate

The administration listener can terminate TLS itself. Store certificate files
outside the versioned release directory so upgrades do not replace them. A
typical installation uses `/etc/opentw/tls/` for a system service or
`$HOME/opentw/tls/` for a user service.

For a PKCS#12 certificate:

```bash
export OPENTW_ADMIN_CERT_PATH="$HOME/opentw/tls/admin.pfx"
export OPENTW_ADMIN_CERT_PASSWORD="the-pfx-password"
```

For PEM files:

```bash
export OPENTW_ADMIN_CERT_PATH="$HOME/opentw/tls/fullchain.pem"
export OPENTW_ADMIN_KEY_PATH="$HOME/opentw/tls/privkey.pem"
```

Restart OpenTW after changing the certificate. The listener then serves
`https://<linux-host>:2004/`. Keep private keys readable only by the OpenTW
service account. The equivalent command-line options are `--admin-cert-path`,
`--admin-cert-password`, and `--admin-key-path`.

Override defaults with environment variables such as `OPENTW_PORT`,
`OPENTW_HEALTH_PORT`, `OPENTW_ADMIN_PORT`, `OPENTW_STATE_DIR`, and
`OPENTW_MAX_SESSIONS`. Set `OPENTW_ADMIN_TOKEN` before starting the server when
the Linux account is shared with other users.

Stop the foreground process with `Ctrl-C`. OpenTW handles the shutdown signal
and flushes state before exiting. A systemd stop uses `SIGTERM`.

## Package Contents

- `server/OpenTW.Server`: required self-contained server executable
- `server/AdminWeb/`: required web UI assets served by the server
- `admin/OpenTW.Admin`: optional offline state administration executable
- `deploy/linux/start-opentw.sh`: foreground launcher
- `deploy/systemd/opentw.service.example`: optional service template
- `SHA256SUMS`: package file checksums

The server executable is the only process required during normal operation.
The adjacent `AdminWeb` directory is also required if the website will be used.
The separate admin executable is useful for offline validation, backup, and
recovery, but it does not run alongside the server.
