# OpenTW 1.0

OpenTW is a terminal space-trading game server with browser administration.
Build the release solution using the .NET SDK pinned in `global.json`.

```sh
dotnet build OpenTW.Release.slnx -c Release
bash tools/smoke-release.sh osx-arm64 /tmp/opentw-package
```

For unsigned macOS, Linux and Windows packages, see
[Native installers](installers.md).

To publish the macOS and Linux packages through GitHub Actions, push an annotated
tag matching `VERSION`, then update `.github/release-tag` and the release notes
in `.github/native-release-notes.md` on `main`. The release workflow builds from
the existing tag and publishes a new release with SHA-256 checksums. It does not
rewrite tags or overwrite existing releases. The Windows workflow builds and
tests the MSI packages and attaches them to its run as artifacts. After a
successful run, update `.github/release-windows-run` on `main` with the run ID
to attach its MSIs and checksums to the release named in `.github/release-tag`.
The Windows filenames identify the Windows build's source commit independently.

See [Operations](operations.md) for configuration and state recovery. This
source set includes the runtime ANSI artwork, palettes and game help.
There are no bundled imported game presets. Administrators can still import
their own game configurations. OpenTW is distributed under the
[MIT License](../LICENSE); bundled third-party notices are retained.
