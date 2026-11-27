Name:           gpd-control-center-kmods
Version:        1.0.0
Release:        1%{?dist}
Summary:        DKMS kernel modules required by GPD Control Center
License:        GPL-2.0-only AND GPL-3.0-only
URL:            https://github.com/
Vendor:         Deepseek+OpenCode
BuildArch:      noarch

Requires:       dkms
Requires:       kernel-devel-matched
Requires:       kernel-modules-core
Requires:       gcc
Requires:       make
Requires(post): dkms
Requires(preun): dkms

%description
Out-of-tree kernel modules needed by GPD Control Center on Fedora:

  acpi_call           GPL-3.0-only, ALIB TDP through /proc/acpi/call
  iio-trig-hrtimer    GPL-2.0-only, 400 Hz IIO trigger for the bmi260 IMU

These modules are GPL kernel code and are deliberately packaged separately from
the MIT userspace application.

The in-tree gpd_fan hwmon module is provided by kernel-modules-core.

%install
install -d %{buildroot}/usr/src
cp -a %{_sourcedir}/acpi_call-1.2.2 %{buildroot}/usr/src/
cp -a %{_sourcedir}/iio-trig-hrtimer-1.0 %{buildroot}/usr/src/
install -d %{buildroot}%{_datadir}/licenses/gpd-control-center-kmods
install -m644 %{_sourcedir}/LICENSE-acpi_call %{buildroot}%{_datadir}/licenses/gpd-control-center-kmods/LICENSE-acpi_call
install -m644 %{_sourcedir}/LICENSE-iio-trig-hrtimer %{buildroot}%{_datadir}/licenses/gpd-control-center-kmods/LICENSE-iio-trig-hrtimer

%post
systemctl enable dkms.service >/dev/null 2>&1 || :
if [ -x /usr/sbin/dkms ]; then
  dkms add /usr/src/acpi_call-1.2.2 >/dev/null 2>&1 || :
  dkms build -m acpi_call -v 1.2.2 -k "$(uname -r)" >/dev/null 2>&1 || :
  dkms install --force -m acpi_call -v 1.2.2 -k "$(uname -r)" >/dev/null 2>&1 || :
  dkms add /usr/src/iio-trig-hrtimer-1.0 >/dev/null 2>&1 || :
  dkms build -m iio-trig-hrtimer -v 1.0 -k "$(uname -r)" >/dev/null 2>&1 || :
  dkms install --force -m iio-trig-hrtimer -v 1.0 -k "$(uname -r)" >/dev/null 2>&1 || :
fi
depmod -a >/dev/null 2>&1 || :
modprobe acpi_call >/dev/null 2>&1 || :
modprobe iio-trig-hrtimer >/dev/null 2>&1 || :

%preun
if [ "$1" -eq 0 ]; then
  dkms remove acpi_call/1.2.2 --all >/dev/null 2>&1 || :
  dkms remove iio-trig-hrtimer/1.0 --all >/dev/null 2>&1 || :
fi

%files
/usr/src/acpi_call-1.2.2
/usr/src/iio-trig-hrtimer-1.0
%license %{_datadir}/licenses/gpd-control-center-kmods/LICENSE-acpi_call
%license %{_datadir}/licenses/gpd-control-center-kmods/LICENSE-iio-trig-hrtimer

%changelog
* Fri Nov 27 2026 Deepseek+OpenCode - 1.0.0-1
- Initial DKMS dependency package.
