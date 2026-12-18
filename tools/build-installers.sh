#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
output="${1:-$repo_root/bin}"
mkdir -p "$output"
output="$(cd "$output" && pwd)"
shift $(( $# > 0 ? 1 : 0 ))
if [[ $# == 0 ]]; then
  set -- osx-arm64 osx-x64 linux-x64
fi
targets=("$@")
stage="$(mktemp -d "${TMPDIR:-/tmp}/opentw-installers.XXXXXX")"
trap 'rm -rf "$stage"' EXIT
artifact_root="$stage/layout"
templates="$repo_root/deploy/installer"

pack_deb() {
  local root="$1" arch="$2" product="$3" control="$stage/debian"
  mkdir -p "$control"
  install -m 755 "$templates"/linux/debian/* "$control/"
  printf '%s\n' \
    'Package: opentw' "Version: $version-1" "Architecture: $arch" \
    'Maintainer: OpenTW contributors <opentw-server@users.noreply.github.com>' \
    'Section: games' 'Priority: optional' \
    'Depends: init-system-helpers (>= 1.54), systemd, passwd, libc6, libgcc-s1, libstdc++6, libssl3t64 | libssl3, libicu78 | libicu76 | libicu74 | libicu72 | libicu70, libgssapi-krb5-2, zlib1g, ca-certificates, tzdata' \
    'Homepage: https://github.com/opentw-server/opentw' \
    'Description: OpenTW game server and browser administration' \
    ' A self-contained terminal space-trading server with a web admin console.' >"$control/control"
  chmod 644 "$control/control"
  if command -v dpkg-deb >/dev/null; then
    cp -a "$control" "$root/DEBIAN"
    dpkg-deb --root-owner-group --build "$root" "$product"
  else
    local ar_root="$stage/deb-ar"
    mkdir -p "$ar_root"
    printf '2.0\n' >"$ar_root/debian-binary"
    bsdtar --format ustar --uid 0 --gid 0 --uname root --gname root -czf "$ar_root/control.tar.gz" -C "$control" .
    bsdtar --format ustar --uid 0 --gid 0 --uname root --gname root -czf "$ar_root/data.tar.gz" -C "$root" .
    (cd "$ar_root" && ar r "$product" debian-binary control.tar.gz data.tar.gz)
  fi
}

for runtime_id in "${targets[@]}"; do
  source "$repo_root/tools/release-settings.sh"
  case "$runtime_id" in
    osx-arm64|osx-x64)
      command -v pkgbuild >/dev/null
      prefix="/Library/OpenTW/runtime"
      ;;
    linux-x64|linux-arm64)
      command -v rpmbuild >/dev/null
      prefix="/opt/opentw"
      ;;
    *) echo "Unsupported installer runtime: $runtime_id" >&2; exit 2 ;;
  esac
  root="$stage/$runtime_id"
  payload="$root$prefix"
  mkdir -p "$payload"
  OPENTW_LAYOUT_ONLY=1 "$repo_root/tools/publish-release.sh" "$runtime_id" "$artifact_root"
  release="$package_dir"
  cp -a "$release/server" "$release/admin" "$release/notices" "$payload/"
  install -m 644 "$release/LICENSE" "$release/OPERATIONS.md" "$release/VERSION" "$release/BUILD_ID" "$payload/"
  install -m 644 "$repo_root/docs/installers.md" "$payload/INSTALL.md"
  install -m 755 "$templates/start-server.sh" "$templates/setup-storage.sh" "$payload/"

  if [[ "$runtime_id" == osx-* ]]; then
    scripts="$stage/macos-scripts-$runtime_id"
    mkdir -p "$scripts" "$root/Library/LaunchDaemons"
    install -m 755 "$templates/macos/preinstall" "$templates/macos/postinstall" "$scripts/"
    printf '%s\n' "${runtime_id#osx-}" >"$scripts/architecture"
    install -m 644 "$templates/macos/com.opentw.server.plist" "$root/Library/LaunchDaemons/"
    plutil -lint "$root/Library/LaunchDaemons/com.opentw.server.plist"
    pkgbuild --root "$root" --scripts "$scripts" --ownership recommended \
      --identifier org.opentw.server --version "$version" --install-location / "$stage/$package_name.pkg"
    install -m 644 "$stage/$package_name.pkg" "$output/$package_name.pkg"
  else
    mkdir -p "$root/usr/lib/systemd/system" "$root/usr/bin"
    install -m 755 "$templates/linux/setup-linux.sh" "$payload/"
    install -m 644 "$templates/linux/opentw.service" "$root/usr/lib/systemd/system/"
    ln -s ../../opt/opentw/admin/OpenTW.Admin "$root/usr/bin/opentw-admin"
    if [[ "$runtime_id" == linux-x64 ]]; then
      deb_arch=amd64
      rpm_arch=x86_64
    else
      deb_arch=arm64
      rpm_arch=aarch64
    fi
    rpm_root="$stage/rpmbuild-$rpm_arch"
    mkdir -p "$rpm_root"
    rpmbuild -bb --target "$rpm_arch-linux" \
      --define "_topdir $rpm_root" --define "payload_root $root" --define "opentw_version $version" \
      "$templates/linux/opentw.spec"
    install -m 644 "$rpm_root/RPMS/$rpm_arch/opentw-$version-1.$rpm_arch.rpm" "$output/$package_name.rpm"
    pack_deb "$root" "$deb_arch" "$stage/$package_name.deb"
    install -m 644 "$stage/$package_name.deb" "$output/$package_name.deb"
  fi
done

(
  cd "$output"
  for runtime_id in "${targets[@]}"; do
    source "$repo_root/tools/release-settings.sh"
    if [[ "$runtime_id" == osx-* ]]; then
      shasum -a 256 "$package_name.pkg"
    else
      shasum -a 256 "$package_name.deb" "$package_name.rpm"
    fi
  done
) >"$output/OpenTW-installers-SHA256SUMS.txt"
echo "Installers and checksums: $output"
