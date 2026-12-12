#!/usr/bin/env bash
# with-natives.sh — run a command with third-party NATIVE libraries on the loader path.
#
# The Ahwoo.Brutal.* native packages ship per-RID binaries inside the NuGet cache
# (runtimes/<rid>/native/), and plain/runfile builds do not reliably place them next
# to the binary on every OS (CI's DllNotFoundException 'meshoptimizer'). This shim
# prepends, for the current RID: the repo's vendored native/<rid>/ dir, then every
# NuGet runtimes/<rid>/native dir it can find — to the platform loader path, then
# execs the command unchanged.
#
#   ./build/with-natives.sh dotnet run smoke/cpu/AssetsPhysicsSmoke.cs
#
# Windows (git-bash): dirs are appended to PATH (the DLL search path).
# macOS: DYLD_FALLBACK_LIBRARY_PATH (Apple silicon target).
# Linux: LD_LIBRARY_PATH.
set -e

# Vulkan runtime resolution (macOS, KosmicKrisp-only): exports VK_DRIVER_FILES
# (ICD manifest) and AMOYFEELS_KK_LIB (dylib dir — placed FIRST in DIRS below so
# the bundled loader wins the dlopen). Precedence + override: see vk-driver.sh.
. "$(dirname "$0")/vk-driver.sh"
amoyfeels_resolve_vk_driver

case "$(uname -s)" in
  Darwin)
    RID="osx-arm64"   # engine targets Apple silicon only (user-confirmed matrix)
    ;;
  Linux)
    case "$(uname -m)" in
      aarch64|arm64) RID="linux-arm64" ;;
      *)             RID="linux-x64" ;;
    esac
    ;;
  *)  # MINGW/MSYS/CYGWIN on Windows
    # `uname -m` LIES under x64 emulation on ARM64 Windows (reports x86_64).
    # Trust PROCESSOR_ARCHITEW6432 (the real arch when emulated), then the
    # uname -s suffix (MINGW64_NT-…-ARM64), then uname -m as last resort.
    if [ "${PROCESSOR_ARCHITEW6432:-}" = "ARM64" ] || [ "${PROCESSOR_ARCHITECTURE:-}" = "ARM64" ]; then
      RID="win-arm64"
    else
      case "$(uname -s)" in
        *ARM64*) RID="win-arm64" ;;
        *)       RID="win-x64" ;;
      esac
    fi
    ;;
esac

shopt -s nullglob

# 1) repo-vendored natives (see RELEASING.md §4) — take precedence.
DIRS=( "native/$RID" "native/$RID/native" )

# 0) bundled Vulkan runtime FIRST on macOS — libvulkan + KosmicKrisp must win
#    the dlopen over Homebrew/NuGet copies (games run out of the box).
if [ -n "${AMOYFEELS_KK_LIB:-}" ]; then
  DIRS=( "$AMOYFEELS_KK_LIB" "${DIRS[@]}" )
fi

# 2) macOS: Homebrew's lib dir first-class, so GLFW's dlopen finds libvulkan on Apple
#    silicon (the with-vulkan.sh fix). It must live HERE, not only in a wrapper:
#    DYLD_* variables are stripped at an exec into /bin/bash (restricted binary), so a
#    parent script's export does NOT survive into this script — and with-natives.sh is
#    the documented single entry point for the local gauntlet.
if [ "$RID" = "osx-arm64" ] && [ -d /opt/homebrew/lib ]; then
  DIRS+=( "/opt/homebrew/lib" )
fi

# 2) every NuGet package's runtimes/<rid>/native dir (managed packages that embed
#    natives, e.g. ahwoo.brutal.freetype, and the *.native companions).
NUGET_ROOT="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
for d in "$NUGET_ROOT"/*/*/runtimes/"$RID"/native; do
  DIRS+=( "$d" )
done

# Keep only existing directories.
PATHS=()
for d in "${DIRS[@]}"; do
  [ -d "$d" ] && PATHS+=( "$(cd "$d" && pwd)" )
done

if [ "${#PATHS[@]}" -gt 0 ]; then
  JOINED=$(IFS=:; echo "${PATHS[*]}")
  # --check: report what would go on the loader path (empty output = nothing to
  # load, so CI can honestly skip native-dependent smokes instead of crashing).
  if [ "${1:-}" = "--check" ]; then
    echo "$JOINED"
    exit 0
  fi
  case "$RID" in
    osx-*)   export DYLD_FALLBACK_LIBRARY_PATH="$JOINED${DYLD_FALLBACK_LIBRARY_PATH:+:$DYLD_FALLBACK_LIBRARY_PATH}" ;;
    linux-*) export LD_LIBRARY_PATH="$JOINED${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" ;;
    *)       export PATH="$PATH:$JOINED" ;;
  esac
elif [ "${1:-}" = "--check" ]; then
  exit 0
fi

exec "$@"
