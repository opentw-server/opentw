# OpenTW native installers

The installers include the game server, its built-in web admin service, the
OpenTW administration CLI, and the .NET runtime. No separate web server or
.NET SDK is required on the target machine.

## Install and sign in

- **macOS 14 or newer:** select the unsigned `osx-arm64.pkg` on Apple Silicon
  or `osx-x64.pkg` on Intel (filenames also include the version and build ID).
  Install onto the startup volume, for example:
  `sudo installer -pkg ./<package>.pkg -target /`.
- **Debian/Ubuntu:** install the matching package with
  `sudo apt install ./<package>.deb`.
- **Fedora/RHEL family:** install the matching package with
  `sudo dnf install ./<package>.rpm`.

Open [http://127.0.0.1:2004/](http://127.0.0.1:2004/) on the host. Sign in as
`admin` using the generated password. View it locally as an administrator:

```sh
# macOS
sudo sed -n 's/^OPENTW_ADMIN_PASSWORD=//p' /Library/OpenTW/config/opentw.env
# Linux
sudo sed -n 's/^OPENTW_ADMIN_PASSWORD=//p' /etc/opentw/opentw.env
```

This is the initial password only. Use Settings > Accounts in the browser to
change it. Remote management defaults to an SSH tunnel:
`ssh -L 2004:127.0.0.1:2004 user@server`. Gameplay listens on TCP 2002;
health and browser administration default to localhost. The installer makes
no firewall changes. Do not expose the browser admin listener over plaintext
HTTP; use the tunnel or configure TLS before opening it to a network.

## Services and data

| | macOS | Linux |
|---|---|---|
| Startup service | `com.opentw.server` (system launchd) | `opentw.service` (systemd) |
| Configuration | `/Library/OpenTW/config/opentw.env` | `/etc/opentw/opentw.env` |
| Game state | `/Library/OpenTW/data` | `/var/lib/opentw` |
| Logs | `/Library/Logs/OpenTW` | `journalctl -u opentw.service` |
| CLI | `/Library/OpenTW/runtime/admin/OpenTW.Admin` | `opentw-admin` |

The service runs under a dedicated unprivileged account. Upgrades keep the
configuration and games; Linux package removal does not delete them. Back
them up before upgrading or switching from a hand-installed server. Do not
run a second copy against the same state or ports. Stop the service before
using the CLI for offline operations.

## Build

```sh
OPENTW_BUILD_ID=$(git rev-parse --short HEAD) bash tools/build-installers.sh bin
```

The default build creates macOS arm64/x64 packages and Linux x64 DEB/RPM
packages. To build only certain targets, list runtime IDs after the output
directory. Linux arm64 is also supported by the build script when its .NET
runtime packs are available. Building the macOS packages requires macOS
`pkgbuild`. Linux packaging requires `rpmbuild` and either `dpkg-deb` or
`bsdtar` and `ar`. The output includes SHA-256 checksums for release uploads.
