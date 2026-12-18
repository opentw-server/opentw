%global __os_install_post %{nil}
%global _build_id_links none
%global debug_package %{nil}

Name: opentw
Version: %{opentw_version}
Release: 1
Summary: OpenTW space-trading game server and web administration
License: MIT
URL: https://github.com/opentw-server/opentw
AutoReqProv: no
Requires: systemd, shadow-utils, glibc, libgcc, libstdc++, libicu, openssl-libs, zlib, krb5-libs, ca-certificates, tzdata, coreutils

%description
OpenTW is a terminal space-trading game server with a built-in web admin console.

%install
mkdir -p "%{buildroot}"
cp -a "%{payload_root}/." "%{buildroot}/"

%post
/opt/opentw/setup-linux.sh || exit $?
if [ -d /run/systemd/system ]; then
    systemctl daemon-reload || exit $?
    if [ "$1" -eq 1 ]; then
        systemctl enable --now opentw.service || exit $?
    else
        systemctl try-restart opentw.service || exit $?
    fi
elif [ "$1" -eq 1 ]; then
    systemctl --root=/ enable opentw.service || exit $?
fi

%preun
if [ "$1" -eq 0 ]; then
    if [ -d /run/systemd/system ]; then
        systemctl disable --now opentw.service || exit $?
    else
        systemctl --root=/ disable opentw.service || exit $?
    fi
fi

%postun
if [ "$1" -eq 0 ] && [ -d /run/systemd/system ]; then
    systemctl daemon-reload || exit $?
fi

%files
%defattr(-,root,root,-)
/opt/opentw
/usr/bin/opentw-admin
/usr/lib/systemd/system/opentw.service
