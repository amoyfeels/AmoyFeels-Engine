#!/usr/bin/env bash
# build-pkg.sh — build the macOS SDK installer (.pkg), signed + notarized when the
# secrets are present, unsigned (dev) otherwise.
#
#   ./installer/macos/build-pkg.sh [version] [out-dir]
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
cd "$(dirname "$0")/../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-_installer}"
mkdir -p "$OUT"

STAGE="$OUT/.stage-pkg"
bash ./installer/stage-payload.sh "$STAGE" "$VERSION"

# Build the payload root: additive install of sdk/<version> + feed slice.
ROOT="$OUT/.root-pkg"
rm -rf "$ROOT"
mkdir -p "$ROOT/usr/local/amoyfeels/sdk/$VERSION" "$ROOT/usr/local/amoyfeels/feed"
cp -R "$STAGE/sdk/." "$ROOT/usr/local/amoyfeels/sdk/$VERSION/"
cp "$STAGE"/feed/*.nupkg "$ROOT/usr/local/amoyfeels/feed/"

# Build native macOS desktop shell (/Applications/AmoyFeels Hub.app) via swiftc.
if [ -f installer/macos/hub/AmoyFeelsHub.swift ] && command -v swiftc >/dev/null 2>&1; then
  HUB_APP="$ROOT/Applications/AmoyFeels Hub.app"
  mkdir -p "$HUB_APP/Contents/MacOS" "$HUB_APP/Contents/Resources"
  swiftc -O -framework Cocoa -framework WebKit \
    installer/macos/hub/AmoyFeelsHub.swift \
    -o "$HUB_APP/Contents/MacOS/AmoyFeelsHub"
  cat > "$HUB_APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>AmoyFeels Hub</string>
  <key>CFBundleDisplayName</key><string>AmoyFeels Hub</string>
  <key>CFBundleIdentifier</key><string>com.amoyfeels.hub</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleExecutable</key><string>AmoyFeelsHub</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSAppTransportSecurity</key>
  <dict><key>NSAllowsLocalNetworking</key><true/></dict>
</dict>
</plist>
PLIST
  echo "built desktop app -> /Applications/AmoyFeels Hub.app"
fi

SCRIPTS="$OUT/.scripts-pkg"
rm -rf "$SCRIPTS"; mkdir -p "$SCRIPTS"
cp installer/macos/scripts/postinstall "$SCRIPTS/postinstall"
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
