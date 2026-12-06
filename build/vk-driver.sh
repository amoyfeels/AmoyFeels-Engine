#!/usr/bin/env bash
# vk-driver.sh — resolve the macOS Vulkan runtime (SOURCED by with-vulkan.sh and
# with-natives.sh; never executed directly).
#
# KosmicKrisp ONLY (user decision 2026-12): MoltenVK is deprecated by Khronos
# (2026-11-25) and is neither scripted nor bundled. Official Mac requirement:
# Apple silicon + macOS 26+. Intel Macs and macOS < 26 are unsupported.
#
# Precedence:
#   0. AMOYFEELS_VK_DRIVER   explicit ICD json path — or "system" to opt out and
#                            let the platform loader search its own locations
#   1. bundled repo runtime  native/vulkan-osx-arm64/vulkan/icd.d/ (games run
#                            out of the box from a checkout)
#   2. scoped installs       ~/Tools/kosmickrisp (probe layout), ~/VulkanSDK/*
#   3. system loader         unchanged — user-land, not our support
#
# Exports: VK_DRIVER_FILES / VK_ICD_FILENAMES (both point at the chosen ICD
# manifest) and AMOYFEELS_KK_LIB (the dylib dir, so callers can put it FIRST on
# the loader path — bundled loader must win the dlopen("libvulkan.1.dylib")).

amoyfeels_resolve_vk_driver() {
  [ "$(uname -s)" = "Darwin" ] || return 0

  local repo icd d
  repo="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
  icd=""

  if [ -n "${AMOYFEELS_VK_DRIVER:-}" ]; then
    case "$AMOYFEELS_VK_DRIVER" in
      system) return 0 ;;
      *)      icd="$AMOYFEELS_VK_DRIVER" ;;
    esac
  else
    for d in \
      "$repo/native/vulkan-osx-arm64/vulkan/icd.d/libkosmickrisp_icd.json" \
      "$HOME/Tools/kosmickrisp/macOS/share/vulkan/icd.d/libkosmickrisp_icd.json" \
      "$HOME"/VulkanSDK/*/macOS/share/vulkan/icd.d/libkosmickrisp_icd.json
    do
      [ -f "$d" ] && { icd="$d"; break; }
    done
  fi

  if [ -z "$icd" ] || [ ! -f "$icd" ]; then
    echo "warn: KosmicKrisp runtime not found — Vulkan runs will likely fail." >&2
    echo "      Install the LunarG Vulkan SDK (vulkan.lunarg.com) or run from an" >&2
    echo "      AmoyFeels checkout (native/vulkan-osx-arm64). AMOYFEELS_VK_DRIVER=<icd.json>" >&2
    echo "      overrides. See ARCHITECTURE.md 'Vulkan on macOS'." >&2
    return 0
  fi

  export VK_DRIVER_FILES="$icd"
  export VK_ICD_FILENAMES="$icd"   # legacy alias, harmless on current loaders

  # The dylibs: bundled layout keeps them two levels up (…/vulkan-osx-arm64/),
  # the LunarG SDK layout three (…/macOS/lib). Probe both.
  for d in "$(dirname "$icd")/../.." "$(dirname "$icd")/../../../lib"; do
    if [ -f "$d/libvulkan.1.dylib" ] || [ -f "$d/libvulkan_kosmickrisp.dylib" ]; then
      AMOYFEELS_KK_LIB="$(cd "$d" && pwd)"
      export AMOYFEELS_KK_LIB
      break
    fi
  done
}
