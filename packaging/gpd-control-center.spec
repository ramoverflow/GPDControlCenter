Name:           gpd-control-center
Version:        1.0.0
Release:        1%{?dist}
Summary:        Native control center and daemon for the GPD Win Max 2
License:        MIT
URL:            https://github.com/
Vendor:         Deepseek+OpenCode
BuildArch:      x86_64
ExclusiveArch:  x86_64

Requires:       systemd
Requires:       libglvnd-glx
Requires:       libglvnd-egl
Requires:       fontconfig
Requires:       freetype
Requires:       wireplumber
Requires:       google-noto-sans-cjk-vf-fonts
Requires:       kernel-modules-core
Requires:       gpd-control-center-kmods = %{version}-%{release}
Requires(post): systemd
Requires(preun): systemd
Requires(postun): systemd

%global debug_package %{nil}

%description
GPD Control Center provides a native daemon and Avalonia desktop UI for the
GPD Win Max 2 (G1619-04): TDP, fan curves, PS4/Xbox/Switch Pro controller
emulation, gyro, WinControls, monitoring, screen brightness and PipeWire volume.

A Product Made By Deepseek+OpenCode

%install
install -d %{buildroot}%{_bindir}
install -d %{buildroot}%{_unitdir}
install -d %{buildroot}%{_udevrulesdir}
install -d %{buildroot}%{_datadir}/applications
install -d %{buildroot}%{_datadir}/icons/hicolor/256x256/apps
install -d %{buildroot}%{_datadir}/icons/hicolor/scalable/apps
install -d %{buildroot}%{_prefix}/lib/gpd-control-center/desktop
install -d %{buildroot}%{_prefix}/lib/modules-load.d
install -d %{buildroot}%{_sysconfdir}/gpd-control-center
install -d %{buildroot}%{_datadir}/licenses/gpd-control-center
install -d %{buildroot}%{_datadir}/doc/gpd-control-center

install -m755 %{_sourcedir}/daemon/gpd-daemon %{buildroot}%{_bindir}/gpd-daemon
cp -a %{_sourcedir}/desktop/. %{buildroot}%{_prefix}/lib/gpd-control-center/desktop/
rm -f %{buildroot}%{_prefix}/lib/gpd-control-center/desktop/*.dbg
ln -s ../lib/gpd-control-center/desktop/gpd-control-center %{buildroot}%{_bindir}/gpd-control-center

install -m644 %{_sourcedir}/gpd-daemon.service %{buildroot}%{_unitdir}/gpd-daemon.service
install -m644 %{_sourcedir}/99-gpd-control-center.rules %{buildroot}%{_udevrulesdir}/99-gpd-control-center.rules
install -m644 %{_sourcedir}/gpd-control-center.conf %{buildroot}%{_prefix}/lib/modules-load.d/gpd-control-center.conf
install -m644 %{_sourcedir}/gpd-control-center.desktop %{buildroot}%{_datadir}/applications/gpd-control-center.desktop
install -m644 %{_sourcedir}/icons/gpd-control-center.png %{buildroot}%{_datadir}/icons/hicolor/256x256/apps/gpd-control-center.png
install -m644 %{_sourcedir}/icons/gpd-control-center.svg %{buildroot}%{_datadir}/icons/hicolor/scalable/apps/gpd-control-center.svg
install -m644 %{_sourcedir}/config.json %{buildroot}%{_sysconfdir}/gpd-control-center/config.json
install -m644 %{_sourcedir}/LICENSE %{buildroot}%{_datadir}/licenses/gpd-control-center/LICENSE
install -m644 %{_sourcedir}/NOTICE %{buildroot}%{_datadir}/doc/gpd-control-center/NOTICE
install -m644 %{_sourcedir}/README.md %{buildroot}%{_datadir}/doc/gpd-control-center/README.md

%pre
getent group gpdcc >/dev/null || groupadd -r gpdcc || :

%post
systemctl daemon-reload >/dev/null 2>&1 || :
udevadm control --reload-rules >/dev/null 2>&1 || :
systemctl enable gpd-daemon.service >/dev/null 2>&1 || :
systemctl try-restart gpd-daemon.service >/dev/null 2>&1 || :

%preun
if [ "$1" -eq 0 ]; then
  systemctl disable --now gpd-daemon.service >/dev/null 2>&1 || :
fi

%postun
systemctl daemon-reload >/dev/null 2>&1 || :
udevadm control --reload-rules >/dev/null 2>&1 || :

%files
%license %{_datadir}/licenses/gpd-control-center/LICENSE
%doc %{_datadir}/doc/gpd-control-center/README.md
%doc %{_datadir}/doc/gpd-control-center/NOTICE
%{_bindir}/gpd-daemon
%{_bindir}/gpd-control-center
%{_prefix}/lib/gpd-control-center/desktop
%{_unitdir}/gpd-daemon.service
%{_udevrulesdir}/99-gpd-control-center.rules
%{_prefix}/lib/modules-load.d/gpd-control-center.conf
%{_datadir}/applications/gpd-control-center.desktop
%{_datadir}/icons/hicolor/256x256/apps/gpd-control-center.png
%{_datadir}/icons/hicolor/scalable/apps/gpd-control-center.svg
%dir %{_sysconfdir}/gpd-control-center
%config(noreplace) %{_sysconfdir}/gpd-control-center/config.json

%changelog
* Fri Nov 27 2026 Deepseek+OpenCode - 1.0.0-1
- Initial MIT release.
