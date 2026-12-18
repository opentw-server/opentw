## Native installers

- **macOS:** unsigned, unnotarized `.pkg` installers for Apple Silicon and Intel.
- **Linux x86-64:** `.deb` for Debian/Ubuntu and `.rpm` for Fedora/RHEL-family systems.

The installers bundle the game server, its built-in web admin console, the
admin CLI, and the .NET runtime. They configure automatic startup, run the
service under an unprivileged account, and retain game data outside the
executable directory.

Open [the admin console](http://127.0.0.1:2004/) on the server and sign in as
`admin` with the password generated during setup. See the
[installer guide](https://github.com/opentw-server/opentw/blob/main/docs/installers.md)
for installation and remote access instructions. Gameplay listens on TCP 2002.

Use `OpenTW-installers-SHA256SUMS.txt` to verify downloaded files.
