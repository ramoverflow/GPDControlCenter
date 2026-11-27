#!/usr/bin/env bash
set -euo pipefail
if [ "$(id -u)" -ne 0 ]; then echo "Run as root: sudo $0"; exit 1; fi
systemctl disable --now gpd-daemon.service 2>/dev/null || true
rpm -e gpd-control-center 2>/dev/null || true
echo "Removed gpd-control-center. User configuration remains in /etc/gpd-control-center."
