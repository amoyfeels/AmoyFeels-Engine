#!/bin/zsh
# make-app-bundle.sh — assemble, sign and notarize a macOS .app from a published
# NativeAOT binary.
#
#   ./engine/build/make-app-bundle.sh <published-binary> <GameName> [--out <dir>]
#
# Produces <out>/<GameName>.app with the standard layout:
#   <GameName>.app/Contents/MacOS/<binary>
#   <GameName>.app/Contents/Info.plist
#
# Signing/notarization is driven by env vars (never hardcode these):
#   APPLE_SIGNING_IDENTITY   e.g. "Developer ID Application: Your Name (TEAMID)"
#   APPLE_ID                 Apple ID email
#   APPLE_TEAM_ID            e.g. ABCD123456
#   APPLE_APP_PASSWORD       app-specific password (appleid.apple.com -> app passwords)
#
# Without those vars the bundle is assembled UNSIGNED and the script warns and
# exits 0 (dev builds). With them: codesign (hardened runtime + minimal
# entitlements) -> notarytool submit --wait -> stapler.
set -e
cd "$(dirname "$0")/../.."          # repo root

BIN="$1"; NAME="$2"; shift 2 || true
OUT=""
while [ $# -gt 0 ]; do
  case "$1" in
    --out) OUT="$2"; shift 2 ;;
    *) echo "unknown arg: $1" >&2; exit 2 ;;
  esac
done
[ -z "$BIN" ] && { echo "usage: make-app-bundle.sh <published-binary> <GameName> [--out dir]" >&2; exit 2; }
[ -f "$BIN" ] || { echo "no such binary: $BIN" >&2; exit 2; }
OUT="${OUT:-$(dirname "$BIN")}"
APP="$OUT/$NAME.app"

echo "assembling $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS"
cp "$BIN" "$APP/Contents/MacOS/$NAME"
chmod +x "$APP/Contents/MacOS/$NAME"

# Info.plist: engine/build/Info.plist is the template; fill the two names.
sed -e "s/__BUNDLE_NAME__/$NAME/g" \
    -e "s/__BUNDLE_ID__/com.amoyfeels.$(echo "$NAME" | tr 'A-Z' 'a-z')/g" \
    engine/build/Info.plist > "$APP/Contents/Info.plist"

if [ -z "$APPLE_SIGNING_IDENTITY" ]; then
  echo "WARN: APPLE_SIGNING_IDENTITY not set — $APP is UNSIGNED (dev only)."
  echo "      Set APPLE_SIGNING_IDENTITY / APPLE_ID / APPLE_TEAM_ID / APPLE_APP_PASSWORD to ship."
  exit 0
fi

echo "codesign (hardened runtime + minimal entitlements)"
codesign --force --options runtime --timestamp \
  --entitlements engine/build/entitlements.plist \
  --sign "$APPLE_SIGNING_IDENTITY" "$APP"
codesign --verify --deep --strict "$APP"
spctl --assess --type execute "$APP" || echo "WARN: spctl assessment pending notarization"

if [ -z "$APPLE_ID" ] || [ -z "$APPLE_TEAM_ID" ] || [ -z "$APPLE_APP_PASSWORD" ]; then
  echo "WARN: APPLE_ID/APPLE_TEAM_ID/APPLE_APP_PASSWORD not all set — skipping notarization."
  exit 0
fi

echo "notarizing (notarytool submit --wait)"
ZIP="$OUT/$NAME-notarize.zip"
ditto -c -k --keepParent "$APP" "$ZIP"
xcrun notarytool submit "$ZIP" --wait \
  --apple-id "$APPLE_ID" --team-id "$APPLE_TEAM_ID" --password "$APPLE_APP_PASSWORD"
xcrun stapler staple "$APP"
rm -f "$ZIP"
echo "done: $APP (signed + notarized)"
