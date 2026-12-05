#!/usr/bin/env bash
# build-msi.sh — build the Windows SDK installer (MSI, WiX v4).
#
#   ./installer/windows/build-msi.sh [version] [out-dir]
#
# Per-user by default (%LOCALAPPDATA%\AmoyFeels, no admin); machine-wide with
# msiexec ALLUSERS=1 (%ProgramFiles%\AmoyFeels). Layout: sdk\<version>\ + feed\.
#
# Runs wherever the WiX toolset runs (it is .NET-based); the CI workflow builds it
# on the windows runner. Signing (Authenticode) is optional and CI-side — secret
# referenced by name only: WINDOWS_SIGNING_CERT.
set -e
cd "$(dirname "$0")/../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-_installer}"
mkdir -p "$OUT"
for c in cp mkdir rm ls awk sed bash dotnet; do
  command -v "$c" >/dev/null || { echo "::error::build-msi.sh: required command '$c' not found in PATH" >&2; exit 127; }
done

STAGE="$OUT/.stage-msi"
bash ./installer/stage-payload.sh "$STAGE" "$VERSION"
cp installer/windows/payload/feed-register.cmd \
   installer/windows/payload/feed-register-machine.cmd "$STAGE/feed/"

# WiX toolset (v4, .NET tool) — installed locally so we never touch the user's state.
TOOLPATH="$OUT/.wix"
mkdir -p "$TOOLPATH"
dotnet tool install --tool-path "$TOOLPATH" wix > "$OUT/.wix-install.log" 2>&1 \
  || tail -n 15 "$OUT/.wix-install.log" >&2   # "already installed" is fine; anything else must surface
# Windows dotnet tools land as wix.exe (no extensionless shim) — accept both.
WIX=""
for c in "$TOOLPATH/wix" "$TOOLPATH/wix.exe"; do
  [ -x "$c" ] && WIX="$c" && break
done
if [ -z "$WIX" ]; then
  echo "ERROR: wix tool unavailable after 'dotnet tool install --tool-path $TOOLPATH wix'" >&2
  echo "--- tool dir:" >&2; ls -la "$TOOLPATH" >&2
  echo "--- install log tail:" >&2; tail -n 20 "$OUT/.wix-install.log" >&2 2>/dev/null || true
  exit 1
fi
echo "using wix: $WIX"

echo "building AmoyFeelsSDK-$VERSION.msi"
"$WIX" extension add WixToolset.Util.wixext > /dev/null 2>&1 || true
"$WIX" build installer/windows/Product.wxs \
  -ext WixToolset.Util.wixext \
  -d "PayloadDir=$PWD/$STAGE" \
  -d "Version=$VERSION" \
  -o "$OUT/AmoyFeelsSDK-$VERSION.msi"

if [ -n "$WINDOWS_SIGNING_CERT" ]; then
  echo "NOTE: Authenticode signing is done in CI with WINDOWS_SIGNING_CERT (signtool)."
fi
rm -rf "$STAGE"
ls -lh "$OUT/AmoyFeelsSDK-$VERSION.msi" | awk '{print "artifact:", $9, "("$5")"}'
