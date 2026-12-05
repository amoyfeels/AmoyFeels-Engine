#!/usr/bin/env bash
# build-msi.sh — build the Windows SDK installer (MSI).
#
# Toolchain is PINNED on purpose: `dotnet tool install wix` now resolves to
# WiX v7, which gates every command behind the Open Source Maintenance Fee
# EULA (WIX7015) — `wix extension add` fails, and that previously hid behind
# `|| true`, surfacing only as WIX0144 (exit 144) at build time. v6.0.0 gives
# the same authoring semantics WITHOUT the fee gate. The extension is pinned
# to the matching version (the tool probes <ext>/<ver>/wixext6/).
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

# WiX toolset (pinned v6 — see header for the v7/OSMF reason), local tool dir.
TOOLPATH="$OUT/.wix"
mkdir -p "$TOOLPATH"
if [ ! -x "$TOOLPATH/wix" ] && [ ! -x "$TOOLPATH/wix.exe" ]; then
  dotnet tool install --tool-path "$TOOLPATH" wix --version 6.0.0 > "$OUT/.wix-install.log" 2>&1 \
    || { echo "::error::wix tool install FAILED: $(tail -n 10 "$OUT/.wix-install.log" | tr -d '\r' | sed 's/%/%25/g' | awk '{if(n++)printf "%%0A"; printf "%s",$0}')"; exit 1; }
fi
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
echo "using wix: $WIX ($($WIX --version 2>/dev/null | tail -1))"

# Extension must match the tool generation (wixext6/ for the v6 tool). Failure
# here must be LOUD — it is exactly what hid as WIX0144 (exit 144) before.
"$WIX" extension add -g WixToolset.Util.wixext/6.0.0 > "$OUT/.wix-ext.log" 2>&1 \
  || { echo "::error::wix extension add FAILED: $(tail -n 10 "$OUT/.wix-ext.log" | tr -d '\r' | sed 's/%/%25/g' | awk '{if(n++)printf "%%0A"; printf "%s",$0}')"; exit 1; }
"$WIX" build installer/windows/Product.wxs \
  -ext WixToolset.Util.wixext \
  -d "PayloadDir=$PWD/$STAGE" \
  -d "Version=$VERSION" \
  -o "$OUT/AmoyFeelsSDK-$VERSION.msi" > "$OUT/.wix-build.log" 2>&1 \
  || { echo "::error::wix build FAILED (exit code = WIX error number): $(tail -n 10 "$OUT/.wix-build.log" | tr -d '\r' | sed 's/%/%25/g' | awk '{if(n++)printf "%%0A"; printf "%s",$0}')"; tail -n 30 "$OUT/.wix-build.log" | sed 's/^/  /'; exit 1; }

if [ -n "$WINDOWS_SIGNING_CERT" ]; then
  echo "NOTE: Authenticode signing is done in CI with WINDOWS_SIGNING_CERT (signtool)."
fi
rm -rf "$STAGE"
ls -lh "$OUT/AmoyFeelsSDK-$VERSION.msi" | awk '{print "artifact:", $9, "("$5")"}'
