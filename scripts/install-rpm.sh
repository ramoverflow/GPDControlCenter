#!/usr/bin/env bash
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then
  echo "Run as root: sudo $0"
  exit 1
fi
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
KMOD_RPM="$(find "$ROOT/dist" -name 'gpd-control-center-kmods-*.rpm' -type f 2>/dev/null | sort | tail -1 || true)"
APP_RPM="$(find "$ROOT/dist" -name 'gpd-control-center-[0-9]*.rpm' -type f 2>/dev/null | sort | tail -1 || true)"
if [ -z "$KMOD_RPM" ] || [ -z "$APP_RPM" ]; then
  echo "Missing RPMs in $ROOT/dist; run scripts/build-rpm.sh first."
  exit 1
fi

echo "Stopping old Handheld Daemon services if present."
systemctl stop 'hhd_local@*' 'hhd@*' hhd 2>/dev/null || true
systemctl disable 'hhd_local@*' 'hhd@*' hhd 2>/dev/null || true

if [ -d /etc/hhd ] && [ ! -d /var/backups/hhd-pre-gpdcc ]; then
  mkdir -p /var/backups/hhd-pre-gpdcc
  cp -a /etc/hhd /var/backups/hhd-pre-gpdcc/ || true
  echo "Backed up /etc/hhd to /var/backups/hhd-pre-gpdcc/hhd"
fi

# Let dnf resolve dkms/kernel-devel instead of using a bare rpm transaction.
if command -v dnf >/dev/null 2>&1; then
  dnf install -y --nogpgcheck "$KMOD_RPM" "$APP_RPM"
  # Refresh package metadata/scriptlets even when the same NEVRA was already
  # installed (development rebuilds).
  rpm -Uvh --replacepkgs --nosignature "$KMOD_RPM" "$APP_RPM" 2>/dev/null || true
else
  rpm -Uvh --replacepkgs --nosignature "$KMOD_RPM" "$APP_RPM"
fi

getent group gpdcc >/dev/null || groupadd -r gpdcc
if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
  usermod -aG gpdcc "$SUDO_USER" || true
  echo "Added $SUDO_USER to group gpdcc. Log out/in before launching the UI."
fi

systemctl daemon-reload
udevadm control --reload-rules || true
# dkms normally builds in %post; run autoinstall once more to cover a kernel
# update that raced with package installation.
dkms autoinstall >/dev/null 2>&1 || true
depmod -a >/dev/null 2>&1 || true
modprobe acpi_call >/dev/null 2>&1 || true
modprobe iio-trig-hrtimer >/dev/null 2>&1 || true
systemctl enable --now gpd-daemon.service
systemctl --no-pager --full status gpd-daemon.service || true

echo
echo "Dependency checks:"
gpd-daemon --diagnose || true
