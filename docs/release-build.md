# OpenTW 1.0

OpenTW is a terminal space-trading game server with browser administration.
Build the release solution using the .NET SDK pinned in `global.json`.

```sh
dotnet build OpenTW.Release.slnx -c Release
bash tools/smoke-release.sh osx-arm64 /tmp/opentw-package
```

For unsigned macOS packages and Linux DEB/RPM installers, see
[Native installers](installers.md).

See [Operations](operations.md) for configuration and state recovery. This
source set includes the runtime ANSI artwork, palettes and game help.
There are no bundled imported game presets. Administrators can still import
their own game configurations. OpenTW is distributed under the
[MIT License](../LICENSE); bundled third-party notices are retained.
