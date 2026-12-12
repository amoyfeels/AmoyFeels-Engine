#!/usr/bin/env bash
# with-vulkan.sh — run a command with the AmoyFeels Vulkan runtime resolved
# (macOS). KosmicKrisp-only: MoltenVK is deprecated (Khronos 2026-11-25) and is
# neither bundled nor scripted. Official Mac requirement: Apple silicon +
# macOS 26+ (Intel Macs / macOS < 26 unsupported — see ARCHITECTURE.md).
#
# Resolves the driver via build/vk-driver.sh (bundled native/vulkan-osx-arm64 →
# scoped installs → system loader; AMOYFEELS_VK_DRIVER=<icd.json> overrides,
# AMOYFEELS_VK_DRIVER=system opts out). Then:
#   - puts the runtime's lib dir FIRST on DYLD_FALLBACK_LIBRARY_PATH so GLFW's
#     dlopen("libvulkan.1.dylib") finds OUR loader (this shim is needed at all
#     because dyld's default search misses non-/usr/local locations on arm64);
#   - exports VK_DRIVER_FILES/VK_ICD_FILENAMES pointing at the chosen ICD.
#
# Usage: ./build/with-vulkan.sh dotnet run smoke/gpu/Render2DSmoke.cs
set -e
. "$(dirname "$0")/vk-driver.sh"
amoyfeels_resolve_vk_driver

if [ -n "${AMOYFEELS_KK_LIB:-}" ]; then
  export DYLD_FALLBACK_LIBRARY_PATH="$AMOYFEELS_KK_LIB:/opt/homebrew/lib${DYLD_FALLBACK_LIBRARY_PATH:+:$DYLD_FALLBACK_LIBRARY_PATH}"
else
  export DYLD_FALLBACK_LIBRARY_PATH="/opt/homebrew/lib${DYLD_FALLBACK_LIBRARY_PATH:+:$DYLD_FALLBACK_LIBRARY_PATH}"
fi
exec "$@"
