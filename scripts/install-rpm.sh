#!/usr/bin/env bash
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then
  echo "Run as root: sudo $0"
  exit 1
fi
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RPM="$(find "$ROOT/dist" -name 'gpd-control-center-*.rpm' -type f 2>/dev/null | sort | tail -1 || true)"
if [ -z "$RPM" ]; then
  echo "No RPM in $ROOT/dist; run scripts/build-rpm.sh first."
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

rpm -Uvh --replacepkgs --nosignature "$RPM"
getent group gpdcc >/dev/null || groupadd -r gpdcc
if [ -n "${SUDO_USER:-}" ] && [ "$SUDO_USER" != root ]; then
  usermod -aG gpdcc "$SUDO_USER" || true
  echo "Added $SUDO_USER to group gpdcc. Log out/in before launching the UI."
fi
systemctl daemon-reload
udevadm control --reload-rules || true
systemctl enable --now gpd-daemon.service
systemctl --no-pager --full status gpd-daemon.service || true
