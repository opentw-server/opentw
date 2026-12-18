#!/usr/bin/env bash

# Shared by packaging and smoke tests so they resolve the same artifact.
read -r version <"$repo_root/VERSION"
version="${version%$'\r'}"
build_id="${OPENTW_BUILD_ID:-local}"
if [[ -n "${OPENTW_VERSION:-}" && "$OPENTW_VERSION" != "$version" ]]; then
  echo "OPENTW_VERSION must match VERSION ($version); identify builds with OPENTW_BUILD_ID." >&2
  exit 2
fi
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "Invalid release version in VERSION: $version" >&2
  exit 2
fi
if [[ ! "$build_id" =~ ^[A-Za-z0-9][A-Za-z0-9._-]*$ ]]; then
  echo "Invalid OPENTW_BUILD_ID: $build_id" >&2
  exit 2
fi
package_name="opentw-$version-$runtime_id-$build_id"
package_dir="$artifact_root/$package_name"
