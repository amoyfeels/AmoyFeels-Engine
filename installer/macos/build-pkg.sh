#!/bin/zsh
# build-pkg.sh — build the macOS SDK installer (.pkg), signed + notarized when the
# secrets are present, unsigned (dev) otherwise.
#
#   ./engine/installer/macos/build-pkg.sh [version] [out-dir]
#
# Layout installed (version-stamped, side-by-side — new versions never remove old):
#   /usr/local/amoyfeels/sdk/<version>/   starter + offline docs + VERSION
#   /usr/local/amoyfeels/feed/            shared NuGet feed (all versions, merged)
#
# Receipt is per-version (com.amoyfeels.sdk.<version>) so each version can be
# forgotten independently:  sudo pkgutil --forget com.amoyfeels.sdk.<version>
#
# Signing env (by name only, never in code):
#   APPLE_INSTALLER_SIGNING_IDENTITY  "Developer ID Installer: Your Name (TEAMID)"
#   APPLE_ID / APPLE_TEAM_ID / APPLE_APP_PASSWORD   (notarytool, same as app flow)
set -e
cd "$(dirname "$0")/../../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-engine/_installer}"
mkdir -p "$OUT"

STAGE="$OUT/.stage-pkg"
./engine/installer/stage-payload.sh "$STAGE" "$VERSION"

# Build the payload root: additive install of sdk/<version> + feed slice.
ROOT="$OUT/.root-pkg"
rm -rf "$ROOT"
mkdir -p "$ROOT/usr/local/amoyfeels/sdk/$VERSION" "$ROOT/usr/local/amoyfeels/feed"
rsync -a "$STAGE/sdk/" "$ROOT/usr/local/amoyfeels/sdk/$VERSION/"
cp "$STAGE"/feed/*.nupkg "$ROOT/usr/local/amoyfeels/feed/"

SCRIPTS="$OUT/.scripts-pkg"
rm -rf "$SCRIPTS"; mkdir -p "$SCRIPTS"
cp engine/installer/macos/scripts/postinstall "$SCRIPTS/postinstall"
chmod +x "$SCRIPTS/postinstall"

SAFE_VERSION="$(echo "$VERSION" | tr '.' '-')"
IDENT="com.amoyfeels.sdk.$SAFE_VERSION"
PKG="$OUT/AmoyFeelsSDK-$VERSION.pkg"

echo "building $PKG"
pkgbuild --root "$ROOT" --identifier "$IDENT" --version "$VERSION" \
  --scripts "$SCRIPTS" "$OUT/payload.pkg" > /dev/null

if [ -n "$APPLE_INSTALLER_SIGNING_IDENTITY" ]; then
  productbuild --package "$OUT/payload.pkg" --sign "$APPLE_INSTALLER_SIGNING_IDENTITY" "$PKG"
  if [ -n "$APPLE_ID" ] && [ -n "$APPLE_TEAM_ID" ] && [ -n "$APPLE_APP_PASSWORD" ]; then
    echo "notarizing installer"
    xcrun notarytool submit "$PKG" --wait \
      --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD"
    xcrun stapler staple "$PKG"
    echo "done: $PKG (signed + notarized)"
  else
    echo "WARN: APPLE_ID/APPLE_TEAM_ID/APPLE_APP_PASSWORD not all set — $PKG is signed but NOT notarized."
  fi
else
  productbuild --package "$OUT/payload.pkg" "$PKG"
  echo "WARN: APPLE_INSTALLER_SIGNING_IDENTITY not set — $PKG is UNSIGNED (dev only)."
fi
rm -rf "$OUT/payload.pkg" "$ROOT" "$SCRIPTS" "$STAGE"
ls -lh "$PKG" | awk '{print "artifact:", $9, "("$5")"}'
