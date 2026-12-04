#!/bin/zsh
# build-tar.sh — portable fallback: tarball + install.sh / uninstall.sh.
#
#   ./engine/installer/linux/build-tar.sh [version] [out-dir]
#
# Works on ANY distro (and on macOS for testing): extracts to /opt/amoyfeels
# (override with PREFIX), registers the amoyfeels-local NuGet source, same
# side-by-side layout and shared-feed policy as the .deb/.rpm.
set -e
cd "$(dirname "$0")/../../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-engine/_installer}"
mkdir -p "$OUT"

STAGE="$OUT/.stage-tar"
./engine/installer/stage-payload.sh "$STAGE" "$VERSION"
cp engine/installer/linux/tar/install.sh engine/installer/linux/tar/uninstall.sh "$STAGE/"
chmod +x "$STAGE/install.sh" "$STAGE/uninstall.sh"

TAR="$OUT/AmoyFeelsSDK-$VERSION.tar.gz"
tar -czf "$TAR" -C "$STAGE" .
rm -rf "$STAGE"
ls -lh "$TAR" | awk '{print "artifact:", $9, "("$5")"}'
echo "use: tar -xzf $(basename "$TAR") && sudo ./install.sh $VERSION"
