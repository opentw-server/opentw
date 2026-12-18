# OpenTW 1.0

OpenTW is a terminal space-trading game server with browser administration.
Build the release solution using the .NET SDK pinned in `global.json`.

```sh
dotnet build OpenTW.Release.slnx -c Release
bash tools/smoke-release.sh osx-arm64 /tmp/opentw-package
```

See [Operations](operations.md) for configuration and state recovery. This
source set has built-in text help, no bundled imported game presets, and no
optional legacy artwork or tip catalog. Administrators can still import
their own game configurations. OpenTW is distributed under the
[MIT License](../LICENSE); bundled third-party notices are retained.
