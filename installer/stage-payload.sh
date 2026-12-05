#!/usr/bin/env bash
# stage-payload.sh — assemble the SDK payload used by every installer.
#
#   ./installer/stage-payload.sh <stage-dir> [version]
#
# CONTRACT (documented in docs/customer/INSTALL.md) — <stage-dir> receives:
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
cd "$(dirname "$0")/../.."          # repo root

DEST="$1"; VERSION="${2:-0.1.0-sdk}"
[ -z "$DEST" ] && { echo "usage: stage-payload.sh <stage-dir> [version]" >&2; exit 2; }
rm -rf "$DEST"
mkdir -p "$DEST/feed" "$DEST/sdk"

# (a) this version's slice of the shared feed
./build/pack.sh "$VERSION" "$DEST/feed" > /dev/null
echo "staged feed slice: $(ls "$DEST/feed"/*.nupkg | wc -l | tr -d ' ') packages @ $VERSION"

# (b) starter project, versions substituted
mkdir -p "$DEST/sdk/starter"
cp installer/starter/AmoyFeelsStarter.csproj installer/starter/Program.cs \
   installer/starter/README.md "$DEST/sdk/starter/"
sed -i '' "s/__VERSION__/$VERSION/g" "$DEST/sdk/starter/AmoyFeelsStarter.csproj" 2>/dev/null \
  || sed -i "s/__VERSION__/$VERSION/g" "$DEST/sdk/starter/AmoyFeelsStarter.csproj"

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
  cp docs/customer/*.md README.md "$DEST/sdk/docs/"
fi
[ -f "$DEST/sdk/docs/llms.txt" ] && echo "staged docs: full site incl. llms.txt" || echo "staged docs: markdown fallback"

echo "$VERSION" > "$DEST/sdk/VERSION"
echo "payload staged -> $DEST  (feed/ + sdk/)"
