#!/usr/bin/env bash
# pack-vulkan-runtime.sh — pack the bundled macOS Vulkan runtime as a NuGet
# runtime package (AmoyFeels.VulkanMac). NOT a managed package: it carries no
# lib/, only runtimes/osx-arm64/native/ + license texts, mirroring how the
# Ahwoo.Brutal.*.native companion packages ship natives.
#
#   ./build/pack-vulkan-runtime.sh <version> <out-dir>
#
# A game adds `dotnet add package AmoyFeels.VulkanMac` on macOS builds and the
# .NET SDK copies the runtime next to the published binary. The ICD manifest
# uses a RELATIVE library_path, so the flattened native/ layout works as-is:
# the loader resolves ../../libvulkan_kosmickrisp.dylib from vulkan/icd.d/.
#
# License duty (NOTICE requirement): every copy of the runtime must carry
# NOTICE.txt + LICENSES/ — both are packed into the nupkg root.
set -e
cd "$(dirname "$0")/.."   # repo root

VERSION="${1:-0.1.0}"
OUT="${2:-_release}"
SRC="native/vulkan-osx-arm64"

for f in "$SRC/libvulkan.1.dylib" "$SRC/libvulkan_kosmickrisp.dylib" \
         "$SRC/vulkan/icd.d/libkosmickrisp_icd.json" NOTICE.txt \
         LICENSES/Apache-2.0.txt LICENSES/Mesa-MIT.txt; do
  [ -f "$f" ] || { echo "::error::pack-vulkan-runtime.sh: missing $f" >&2; exit 2; }
done

# Guard against Git LFS pointer stubs (132-byte ASCII files when checkout omits lfs: true).
for lib in "$SRC/libvulkan.1.dylib" "$SRC/libvulkan_kosmickrisp.dylib"; do
  size="$(wc -c < "$lib" | tr -d ' ')"
  if [ "$size" -lt 10000 ] || head -n 1 "$lib" 2>/dev/null | grep -q '^version https://git-lfs\.github\.com/'; then
    echo "::error::pack-vulkan-runtime.sh: $lib is a Git LFS pointer ($size bytes), not a real dylib! Run 'git lfs pull' locally or set 'lfs: true' on actions/checkout in CI." >&2
    exit 2
  fi
done
command -v python3 >/dev/null || { echo "::error::pack-vulkan-runtime.sh: python3 required" >&2; exit 127; }
mkdir -p "$OUT"

PKG="$OUT/AmoyFeels.VulkanMac.$VERSION.nupkg"
rm -f "$PKG"

python3 - "$VERSION" "$PKG" <<'PYEOF'
import sys, zipfile, os, hashlib, base64

version, out = sys.argv[1], sys.argv[2]
src = 'native/vulkan-osx-arm64'

# Hand-built XML: inputs above are literals and a validated version string —
# keep every dynamic value XML-escaped regardless (escape rule).
def esc(s):
    return (s.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')
             .replace('"', '&quot;').replace("'", '&apos;'))

nuspec = f'''<?xml version="1.0" encoding="utf-8"?>
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>AmoyFeels.VulkanMac</id>
    <version>{esc(version)}</version>
    <authors>AmoyFeels</authors>
    <requireLicenseAcceptance>false</requireLicenseAcceptance>
    <license type="file">NOTICE.txt</license>
    <description>macOS (Apple silicon) Vulkan runtime for AmoyFeels games: the Vulkan loader (Apache-2.0) and the KosmicKrisp Vulkan-on-Metal driver (MIT, Mesa/LunarG). Ships so games run out of the box — no LunarG SDK install needed. Requires macOS 26+ on Apple silicon; Intel Macs are unsupported. Set VK_DRIVER_FILES to runtimes/osx-arm64/native/vulkan/icd.d/libkosmickrisp_icd.json (the AmoyFeels launch scripts and app-bundle launcher do this automatically).</description>
    <projectUrl>https://engine.amoyfeels.com</projectUrl>
    <copyright>Copyright (c) 2026 AmoyFeels. Bundled components: The Khronos Group (Vulkan Loader, Apache-2.0); Mesa contributors / LunarG (KosmicKrisp, MIT).</copyright>
    <tags>vulkan kosmickrisp macos metal amoyfeels runtime</tags>
  </metadata>
</package>
'''

files = [
    ('NOTICE.txt',                          'NOTICE.txt'),
    ('LICENSES/Apache-2.0.txt',             'LICENSES/Apache-2.0.txt'),
    ('LICENSES/Mesa-MIT.txt',               'LICENSES/Mesa-MIT.txt'),
    (f'{src}/libvulkan.1.dylib',            'runtimes/osx-arm64/native/libvulkan.1.dylib'),
    (f'{src}/libvulkan_kosmickrisp.dylib',  'runtimes/osx-arm64/native/libvulkan_kosmickrisp.dylib'),
    (f'{src}/vulkan/icd.d/libkosmickrisp_icd.json', 'runtimes/osx-arm64/native/vulkan/icd.d/libkosmickrisp_icd.json'),
]

with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    z.writestr('AmoyFeels.VulkanMac.nuspec', nuspec)
    for disk, arc in files:
        z.write(disk, arc)
print(f'packed {out} ({os.path.getsize(out)} bytes)')
PYEOF

echo "vulkan runtime package -> $PKG"
