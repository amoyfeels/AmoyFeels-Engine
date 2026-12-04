#!/bin/zsh
# build-msi.sh — build the Windows SDK installer (MSI, WiX v4).
#
#   ./engine/installer/windows/build-msi.sh [version] [out-dir]
#
# Per-user by default (%LOCALAPPDATA%\AmoyFeels, no admin); machine-wide with
# msiexec ALLUSERS=1 (%ProgramFiles%\AmoyFeels). Layout: sdk\<version>\ + feed\.
#
# Runs wherever the WiX toolset runs (it is .NET-based); the CI workflow builds it
# on the windows runner. Signing (Authenticode) is optional and CI-side — secret
# referenced by name only: WINDOWS_SIGNING_CERT.
set -e
cd "$(dirname "$0")/../../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-engine/_installer}"
mkdir -p "$OUT"

STAGE="$OUT/.stage-msi"
./engine/installer/stage-payload.sh "$STAGE" "$VERSION"
cp engine/installer/windows/payload/feed-register.cmd \
   engine/installer/windows/payload/feed-register-machine.cmd "$STAGE/feed/"

# WiX toolset (v4, .NET tool) — installed locally so we never touch the user's state.
TOOLPATH="$OUT/.wix"
dotnet tool install --tool-path "$TOOLPATH" wix > /dev/null 2>&1 || true
WIX="$TOOLPATH/wix"
[ -x "$WIX" ] || { echo "ERROR: wix tool unavailable (dotnet tool install wix failed)" >&2; exit 1; }

echo "building AmoyFeelsSDK-$VERSION.msi"
"$WIX" extension add WixToolset.Util.wixext > /dev/null 2>&1 || true
"$WIX" build engine/installer/windows/Product.wxs \
  -ext WixToolset.Util.wixext \
  -d "PayloadDir=$PWD/$STAGE" \
  -d "Version=$VERSION" \
  -o "$OUT/AmoyFeelsSDK-$VERSION.msi"

if [ -n "$WINDOWS_SIGNING_CERT" ]; then
  echo "NOTE: Authenticode signing is done in CI with WINDOWS_SIGNING_CERT (signtool)."
fi
rm -rf "$STAGE"
ls -lh "$OUT/AmoyFeelsSDK-$VERSION.msi" | awk '{print "artifact:", $9, "("$5")"}'
