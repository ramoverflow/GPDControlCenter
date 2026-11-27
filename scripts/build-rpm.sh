#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"
"$ROOT/scripts/build.sh"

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
rpmbuild -bb "$TOPDIR/SPECS/gpd-control-center.spec" \
  --define "_topdir $TOPDIR" \
  --define "_sourcedir $TOPDIR/SOURCES" \
  --define "_rpmdir $ROOT/dist"
echo "RPM written to $ROOT/dist"
