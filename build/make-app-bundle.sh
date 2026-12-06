#!/usr/bin/env bash
# make-app-bundle.sh — assemble, sign and notarize a macOS .app from a published
# NativeAOT binary.
#
#   ./build/make-app-bundle.sh <published-binary> <GameName> [--out <dir>]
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
cd "$(dirname "$0")/.."          # repo root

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
cp "$BIN" "$APP/Contents/MacOS/$NAME-bin"
chmod +x "$APP/Contents/MacOS/$NAME-bin"
# Bring the publish output's siblings along: natives (OpenAL/FreeType/zlib/...) resolve
# next to the binary and game assets ride the same folder (publish-matrix.sh stages both
# beside it). Without this the bundle launches and dies on the first dlopen miss.
srcdir="$(dirname "$BIN")"
for f in "$srcdir"/*; do
  base="$(basename "$f")"
  [ "$base" = "$(basename "$BIN")" ] && continue
  cp -R "$f" "$APP/Contents/MacOS/"
done

# Bundle the KosmicKrisp Vulkan runtime (Apple silicon + macOS 26+; MoltenVK is
# deprecated by Khronos and is NOT bundled — see ARCHITECTURE.md 'Vulkan on
# macOS') and a launcher that pins it. VK_DRIVER_FILES survives the hardened
# runtime; the rpath covers dylib lookup when DYLD_* env vars are stripped.
mkdir -p "$APP/Contents/Resources"
cp -R native/vulkan-osx-arm64 "$APP/Contents/Resources/vulkan-runtime"
cp NOTICE.txt "$APP/Contents/Resources/"
cp -R LICENSES "$APP/Contents/Resources/LICENSES"
install_name_tool -add_rpath @executable_path/../Resources/vulkan-runtime \
  "$APP/Contents/MacOS/$NAME-bin" 2>/dev/null || true

cat > "$APP/Contents/MacOS/$NAME" <<LAUNCH
#!/usr/bin/env bash
# AmoyFeels launcher — pins the bundled KosmicKrisp Vulkan runtime.
HERE="\$(cd "\$(dirname "\$0")" && pwd)"
export VK_DRIVER_FILES="\$HERE/../Resources/vulkan-runtime/vulkan/icd.d/libkosmickrisp_icd.json"
export VK_ICD_FILENAMES="\$VK_DRIVER_FILES"
export DYLD_FALLBACK_LIBRARY_PATH="\$HERE/../Resources/vulkan-runtime\${DYLD_FALLBACK_LIBRARY_PATH:+:\$DYLD_FALLBACK_LIBRARY_PATH}"
exec "\$HERE/$NAME-bin" "\$@"
LAUNCH
chmod +x "$APP/Contents/MacOS/$NAME"

# Info.plist: build/Info.plist is the template; fill the two names.
sed -e "s/__BUNDLE_NAME__/$NAME/g" \
    -e "s/__BUNDLE_ID__/com.amoyfeels.$(echo "$NAME" | tr 'A-Z' 'a-z')/g" \
    build/Info.plist > "$APP/Contents/Info.plist"

if [ -z "$APPLE_SIGNING_IDENTITY" ]; then
  echo "WARN: APPLE_SIGNING_IDENTITY not set — $APP is UNSIGNED (dev only)."
  echo "      Set APPLE_SIGNING_IDENTITY / APPLE_ID / APPLE_TEAM_ID / APPLE_APP_PASSWORD to ship."
  exit 0
fi

echo "codesign (hardened runtime + minimal entitlements)"
for dylib in "$APP/Contents/Resources/vulkan-runtime/"*.dylib; do
  [ -f "$dylib" ] && codesign --force --timestamp --sign "$APPLE_SIGNING_IDENTITY" "$dylib"
done
codesign --force --options runtime --timestamp \
  --entitlements build/entitlements.plist \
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
