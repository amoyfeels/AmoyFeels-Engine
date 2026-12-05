#!/usr/bin/env bash
# BRUTAL Vulkan launcher for macOS on Apple silicon.
#
# GLFW internally dlopen()s "libvulkan.1.dylib" using dyld's default search
# paths, which do not include Homebrew's /opt/homebrew/lib on arm64 Macs.
# Without this hint GLFW concludes there is no Vulkan and surface creation
# fails with VK_ERROR_INITIALIZATION_FAILED. BRUTAL's own Vulkan loader has
# /opt/homebrew/lib as a fallback, which is why HelloVulkan works bare.
#
# Usage: ./with-vulkan.sh dotnet run smoke/Render2DSmoke.cs
export DYLD_FALLBACK_LIBRARY_PATH="/opt/homebrew/lib${DYLD_FALLBACK_LIBRARY_PATH:+:$DYLD_FALLBACK_LIBRARY_PATH}"
exec "$@"
