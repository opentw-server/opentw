#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
runtime_id="${1:-osx-arm64}"
artifact_root="${2:-$repo_root/artifacts/release}"
source "$repo_root/tools/release-settings.sh"

if [[ ! "$runtime_id" =~ ^[a-z0-9.-]+$ ]]; then
  echo "Invalid runtime identifier: $runtime_id" >&2
  exit 2
fi
archive_path="$artifact_root/$package_name.tar.gz"
zip_path="$artifact_root/$package_name.zip"

rm -rf "$package_dir"
rm -f "$archive_path"
rm -f "$zip_path"
mkdir -p "$package_dir/server" "$package_dir/admin" "$package_dir/deploy"

publish_args=(
  --configuration Release
  --runtime "$runtime_id"
  --self-contained true
  -p:Version="$version"
  -p:InformationalVersion="$version+$build_id"
  -p:PublishSingleFile=true
  -p:IncludeNativeLibrariesForSelfExtract=true
  -p:DebugType=None
  -p:DebugSymbols=false
)

dotnet publish \
  "$repo_root/src/OpenTW.Server/OpenTW.Server.csproj" \
  "${publish_args[@]}" \
  --output "$package_dir/server"
dotnet publish \
  "$repo_root/src/OpenTW.Admin/OpenTW.Admin.csproj" \
  "${publish_args[@]}" \
  --output "$package_dir/admin"

python3 "$repo_root/tools/collect_runtime_notices.py" \
  "$repo_root/src/OpenTW.Server/obj/project.assets.json" \
  "$package_dir/notices" "$runtime_id"

install -m 0644 "$repo_root/docs/operations.md" "$package_dir/OPERATIONS.md"
install -m 0644 "$repo_root/LICENSE" "$package_dir/LICENSE"
install -m 0644 \
  "$repo_root/deploy/launchd/com.opentw.server.plist.example" \
  "$package_dir/deploy/com.opentw.server.plist.example"
if [[ "$runtime_id" == linux-* ]]; then
  mkdir -p "$package_dir/deploy/linux" "$package_dir/deploy/systemd"
  install -m 0755 \
    "$repo_root/deploy/linux/start-opentw.sh" \
    "$package_dir/deploy/linux/start-opentw.sh"
  install -m 0644 \
    "$repo_root/deploy/systemd/opentw.service.example" \
    "$package_dir/deploy/systemd/opentw.service.example"
  install -m 0644 \
    "$repo_root/docs/linux-testing.md" \
    "$package_dir/README-LINUX.md"
fi
printf '%s\n' "$version" >"$package_dir/VERSION"
printf '%s\n' "$build_id" >"$package_dir/BUILD_ID"
printf '%s\n' "$runtime_id" >"$package_dir/RUNTIME"

(
  cd "$package_dir"
  find . -type f ! -name SHA256SUMS -print0 |
    sort -z |
    xargs -0 shasum -a 256 >SHA256SUMS
)
echo "Built local package: $package_dir"
if [[ "${OPENTW_LAYOUT_ONLY:-0}" != 1 ]]; then
  tar -C "$artifact_root" -czf "$archive_path" "$package_name"
  (
    cd "$artifact_root"
    zip -q -r "$zip_path" "$package_name"
  )
  echo "Built local archive: $archive_path"
  echo "Built local ZIP: $zip_path"
fi
