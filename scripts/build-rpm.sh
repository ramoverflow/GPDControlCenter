#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
"$ROOT/scripts/build.sh"

KMOD_SRC="${GPDCC_KMOD_SRC:-/usr/src}"
for d in acpi_call-1.2.2 iio-trig-hrtimer-1.0; do
  if [ ! -d "$KMOD_SRC/$d" ]; then
    echo "Missing DKMS source: $KMOD_SRC/$d" >&2
    echo "Install/build the GPL kmod sources first, or set GPDCC_KMOD_SRC." >&2
    exit 1
  fi
done

TOPDIR="$ROOT/.build/rpmbuild"
rm -rf "$TOPDIR"
mkdir -p "$TOPDIR"/{SOURCES,SPECS,BUILD,BUILDROOT,RPMS,SRPMS}
cp -a artifacts/daemon "$TOPDIR/SOURCES/"
cp -a artifacts/desktop "$TOPDIR/SOURCES/"
cp packaging/gpd-daemon.service "$TOPDIR/SOURCES/"
cp packaging/99-gpd-control-center.rules "$TOPDIR/SOURCES/"
cp packaging/gpd-control-center.conf "$TOPDIR/SOURCES/"
cp packaging/gpd-control-center.desktop "$TOPDIR/SOURCES/"
cp packaging/config.json "$TOPDIR/SOURCES/"
cp -a packaging/icons "$TOPDIR/SOURCES/"
cp LICENSE README.md NOTICE "$TOPDIR/SOURCES/"
cp packaging/gpd-control-center.spec "$TOPDIR/SPECS/"

# GPL kernel module sources are copied from the build host only; they are not
# stored in the MIT application repository.
cp -a "$KMOD_SRC/acpi_call-1.2.2" "$TOPDIR/SOURCES/"
cp -a "$KMOD_SRC/iio-trig-hrtimer-1.0" "$TOPDIR/SOURCES/"
if [ -f "$KMOD_SRC/hhd-acpi-call/LICENSE" ]; then
  cp "$KMOD_SRC/hhd-acpi-call/LICENSE" "$TOPDIR/SOURCES/LICENSE-acpi_call"
elif [ -f /usr/share/licenses/elfutils/COPYING ]; then
  cp /usr/share/licenses/elfutils/COPYING "$TOPDIR/SOURCES/LICENSE-acpi_call"
else
  echo "Could not find a GPL-3.0 license text for acpi_call" >&2
  exit 1
fi
IIO_LICENSE="/usr/share/licenses/kernel-core/COPYING-$(uname -r)"
if [ -f "$IIO_LICENSE" ]; then
  cp "$IIO_LICENSE" "$TOPDIR/SOURCES/LICENSE-iio-trig-hrtimer"
else
  last_copying="$(ls -1 /usr/share/licenses/kernel-core/COPYING-* 2>/dev/null | tail -1 || true)"
  [ -n "$last_copying" ] && cp "$last_copying" "$TOPDIR/SOURCES/LICENSE-iio-trig-hrtimer" || true
fi
cp packaging/gpd-control-center-kmods.spec "$TOPDIR/SPECS/"

rpmbuild -bb "$TOPDIR/SPECS/gpd-control-center-kmods.spec" \
  --define "_topdir $TOPDIR" \
  --define "_sourcedir $TOPDIR/SOURCES" \
  --define "_rpmdir $ROOT/dist"
rpmbuild -bb "$TOPDIR/SPECS/gpd-control-center.spec" \
  --define "_topdir $TOPDIR" \
  --define "_sourcedir $TOPDIR/SOURCES" \
  --define "_rpmdir $ROOT/dist"
echo "RPMs written to $ROOT/dist"
