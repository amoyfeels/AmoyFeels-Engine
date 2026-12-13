#!/usr/bin/env bash
set -e
# pack.sh — produce .nupkg files for the 26 public AmoyFeels.* packages.
#
#   ./build/pack.sh [VERSION] [OUT_DIR]
#
# VERSION defaults to $VERSION or 0.1.0-local (SemVer per docs/guides/VERSIONING.md;
# pre-1.0, MINOR may break — see that file). OUT_DIR defaults to _nupkgs.
#
# Pack metadata is passed on the command line (no csproj edits): package ids default
# to project names (AmoyFeels.Core etc.), and project references become package
# dependencies at the same version automatically.
#
# TODO(THE BUSINESS DECISION): license metadata is deliberately NOT set —
# ENGINE_LICENSE.md is still a placeholder. Add -p:PackageLicenseExpression=...
# (or PackageLicenseFile) once the license is decided, or NuGet will warn for
# unlicensed packages.
#
# Consumption right now (no feed needed):
#   ./build/pack.sh 0.1.0 ./nupkgs
#   dotnet nuget add source "$PWD/nupkgs" --name amoyfeels-local
#   dotnet add package AmoyFeels.Core --version 0.1.0
set -e
cd "$(dirname "$0")/.."          # repo root

VERSION="${1:-${VERSION:-0.1.0-local}}"
OUT="${2:-_nupkgs}"
mkdir -p "$OUT"

# The public API set — keep in sync with build/assemblies.json (ships:true = packed).
PACKAGES=(
  AmoyFeels.Core AmoyFeels.Ecs AmoyFeels.Render AmoyFeels.Input AmoyFeels.UI
  AmoyFeels.Text AmoyFeels.Story AmoyFeels.Save AmoyFeels.Time AmoyFeels.CrashLog
  AmoyFeels.Permissions AmoyFeels.Physics2D AmoyFeels.Audio AmoyFeels.Packs
  AmoyFeels.Tilemaps AmoyFeels.Animate AmoyFeels.Tween AmoyFeels.Feel
  AmoyFeels.Settings AmoyFeels.Jobs AmoyFeels.Pathfinding AmoyFeels.GameLink
  AmoyFeels.Hosting AmoyFeels.Numerics AmoyFeels.Assets AmoyFeels.Generator
)

for p in "${PACKAGES[@]}"; do
  echo "packing $p $VERSION"
  dotnet pack "src/$p/$p.csproj" -c Release -o "$OUT" --nologo \
    -p:Version="$VERSION" \
    -p:Authors="AmoyFeels" \
    -p:Company="AmoyFeels" \
    -p:Product="AmoyFeels Engine" \
    > /dev/null
done

echo ""
echo "packing AmoyFeels.VulkanMac $VERSION (macOS Vulkan runtime bundle)"
bash ./build/pack-vulkan-runtime.sh "$VERSION" "$OUT"

echo "packed -> $OUT/"
ls -1 "$OUT"/*.nupkg | sed "s|$PWD/||"
