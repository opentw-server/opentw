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
- **Windows:** install the matching `win-x64` or `win-arm64` MSI with
  administrator privileges. This registers and starts the automatic `OpenTW`
  service; it does not add Windows Firewall rules.

Open [http://127.0.0.1:2004/](http://127.0.0.1:2004/) on the host. Sign in as
`admin` using the generated password. View it locally as an administrator:

```sh
# macOS
sudo sed -n 's/^OPENTW_ADMIN_PASSWORD=//p' /Library/OpenTW/config/opentw.env
# Linux
sudo sed -n 's/^OPENTW_ADMIN_PASSWORD=//p' /etc/opentw/opentw.env
```

On Windows, use an elevated PowerShell prompt:
`Get-Content "$env:ProgramData\OpenTW\initial-admin-password.txt"`.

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

On Windows, `Stop-Service OpenTW` stops the service. State and logs are kept in
`%ProgramData%\OpenTW` and survive MSI upgrades and uninstall. The offline CLI
is installed at `%ProgramFiles%\OpenTW\admin\OpenTW.Admin.exe`.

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

To build an unsigned Windows MSI, use PowerShell on Windows with the .NET SDK
specified by `global.json` and Python 3 on PATH. The build restores the pinned
WiX SDK through NuGet; Visual Studio and a separate WiX installation are not
required.

```powershell
powershell -ExecutionPolicy Bypass -File .\tools\build-windows-installer.ps1 -Architecture x64 -BuildId (git rev-parse --short HEAD)
```

Use `-Architecture arm64` for Windows on Arm. The MSI and its SHA-256 checksum
go to `bin` unless `-OutputDirectory` is supplied.
