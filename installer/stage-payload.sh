#!/usr/bin/env bash
# stage-payload.sh — assemble the SDK payload used by every installer.
#
#   ./installer/stage-payload.sh <stage-dir> [version]
#
# CONTRACT (documented in docs/guides/INSTALL.md) — <stage-dir> receives:
#   feed/*.nupkg   the local NuGet feed slice for THIS version (all 20 public
#                  AmoyFeels.* packages). Installers MERGE these into the shared
#                  feed/ folder additively — never deleting other versions' packages.
#   sdk/starter/   minimal game skeleton (PackageReference versions substituted)
#   sdk/docs/      offline docs (_site incl. llms.txt; markdown fallback)
#   sdk/VERSION    the SDK version string
#
# Install destinations (version-stamped, side-by-side):
#   macOS   /usr/local/amoyfeels/{sdk/<version>/, feed/}
#   Windows %LOCALAPPDATA%\AmoyFeels\{sdk\<version>\, feed\}   (per-user default;
#           %ProgramFiles%\AmoyFeels\ when installed with ALLUSERS=1)
#   Linux   /opt/amoyfeels/{sdk/<version>/, feed/}
#
# feed/ is registered ONCE as NuGet source "amoyfeels-local" (idempotent).
set -e
for c in cp mkdir rm ls wc tr sed bash dotnet; do
  command -v "$c" >/dev/null || { echo "::error::stage-payload.sh: required command '$c' not found in PATH" >&2; exit 127; }
done
cd "$(dirname "$0")/.."           # repo root (this script sits ONE level deep:
                                  # installer/ — a ../.. here climbs past the root)

DEST="$1"; VERSION="${2:-0.1.0-sdk}"
[ -z "$DEST" ] && { echo "usage: stage-payload.sh <stage-dir> [version]" >&2; exit 2; }
rm -rf "$DEST"
mkdir -p "$DEST/feed" "$DEST/sdk"

# (a) this version's slice of the shared feed
bash ./build/pack.sh "$VERSION" "$DEST/feed" > /dev/null
echo "staged feed slice: $(ls "$DEST/feed"/*.nupkg | wc -l | tr -d ' ') packages @ $VERSION"

# (b) starter project, versions substituted
mkdir -p "$DEST/sdk/starter"
cp installer/starter/AmoyFeelsStarter.csproj installer/starter/AmoyFeelsStarterGame.cs \
   installer/starter/README.md "$DEST/sdk/starter/"
sed "s/__VERSION__/$VERSION/g" installer/starter/AmoyFeelsStarter.csproj > "$DEST/sdk/starter/.csproj.tmp"
mv "$DEST/sdk/starter/.csproj.tmp" "$DEST/sdk/starter/AmoyFeelsStarter.csproj"

# (b1) amoyfeels CLI (framework-dependent apphost — SDK requires .NET 10 already)
if [ -f tools/AmoyFeels.Cli/AmoyFeels.Cli.csproj ]; then
  mkdir -p "$DEST/sdk/cli"
  dotnet publish tools/AmoyFeels.Cli/AmoyFeels.Cli.csproj -c Release --no-self-contained \
    -p:Version="$VERSION" -o "$DEST/sdk/cli" --nologo > /dev/null
  echo "staged cli: $(ls "$DEST/sdk/cli" | wc -l | tr -d ' ') entries -> sdk/cli/"
fi

# (b1b) AmoyFeels Hub server + Svelte UI bundle -> sdk/hub/
if [ -f tools/AmoyFeels.Editor.Panel/AmoyFeels.Editor.Panel.csproj ]; then
  mkdir -p "$DEST/sdk/hub"
  dotnet publish tools/AmoyFeels.Editor.Panel/AmoyFeels.Editor.Panel.csproj -c Release --no-self-contained \
    -p:Version="$VERSION" -o "$DEST/sdk/hub" --nologo > /dev/null
  if [ -f panel-ui/package.json ]; then
    if command -v npm >/dev/null 2>&1; then
      (cd panel-ui && { [ -d node_modules ] || npm ci --no-audit --no-fund >/dev/null 2>&1; } && npm run build >/dev/null) \
        || echo "WARN: panel-ui build failed — falling back to existing dist or placeholder UI"
    fi
    if [ -f panel-ui/dist/index.html ]; then
      mkdir -p "$DEST/sdk/hub/wwwroot"
      cp -R panel-ui/dist/. "$DEST/sdk/hub/wwwroot/"
      echo "staged hub: server + panel-ui wwwroot -> sdk/hub/"
    else
      echo "staged hub: server only (panel-ui/dist not built)"
    fi
  fi
fi

# (b2) bundled macOS Vulkan runtime (KosmicKrisp + loader, raw copy; the
#      AmoyFeels.VulkanMac nupkg in feed/ is the NuGet route). The .pkg is the
#      only installer that needs it — .msi/.deb/.rpm install on OSes with
#      native Vulkan and bundle NOTHING Vulkan-related.
if [ -d native/vulkan-osx-arm64 ]; then
  mkdir -p "$DEST/sdk/vulkan-runtime"
  cp -R native/vulkan-osx-arm64/. "$DEST/sdk/vulkan-runtime/"
  echo "staged vulkan runtime: $(ls "$DEST/sdk/vulkan-runtime" | wc -l | tr -d ' ') entries"
fi

# (c) offline docs — _site when built, else build it, else markdown fallback
if [ ! -f _site/index.html ]; then
  (cd docfx && dotnet tool restore > /dev/null 2>&1 && dotnet tool run docfx > /dev/null 2>&1) \
    || echo "WARN: docfx build failed — staging markdown docs instead"
fi
mkdir -p "$DEST/sdk/docs"
if [ -f _site/index.html ]; then
  # Portable copy — rsync is absent on Windows git-bash and minimal CI images.
  cp -R _site/. "$DEST/sdk/docs/"
  rm -rf "$DEST/sdk/docs/.well-known"
else
  cp docs/guides/*.md README.md "$DEST/sdk/docs/"
fi
[ -f "$DEST/sdk/docs/llms.txt" ] && echo "staged docs: full site incl. llms.txt" || echo "staged docs: markdown fallback"

echo "$VERSION" > "$DEST/sdk/VERSION"
echo "payload staged -> $DEST  (feed/ + sdk/)"
