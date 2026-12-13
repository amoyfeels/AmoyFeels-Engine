#!/usr/bin/env bash
# build-deb.sh — build the Linux .deb SDK installer (Debian/Ubuntu).
#
#   ./installer/linux/build-deb.sh [version] [out-dir]
#
# Layout (version-stamped, side-by-side):
#   /opt/amoyfeels/sdk/<version>/   starter + docs + VERSION
#   /opt/amoyfeels/feed/            shared NuGet feed (all versions, merged)
#
# Package name is version-stamped (amoyfeels-sdk-<version>) so each version is
# removable on its own:  sudo dpkg -r amoyfeels-sdk-<version>
# The feed (and the amoyfeels-local NuGet source) is shared; the removal scripts
# only touch it when the LAST version goes away (and then only with a reminder).
set -e
cd "$(dirname "$0")/../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-_installer}"
mkdir -p "$OUT"

command -v dpkg-deb > /dev/null || { echo "ERROR: dpkg-deb not found (Debian/Ubuntu only — CI builds this)" >&2; exit 1; }
for c in cp mkdir chmod rm ls awk sed bash; do
  command -v "$c" >/dev/null || { echo "::error::build-deb.sh: required command '$c' not found in PATH" >&2; exit 127; }
done

STAGE="$OUT/.stage-deb"
bash ./installer/stage-payload.sh "$STAGE" "$VERSION"

PKG="amoyfeels-sdk-$VERSION"
ROOT="$OUT/.deb-$VERSION"
rm -rf "$ROOT"
mkdir -p "$ROOT/opt/amoyfeels/sdk/$VERSION" "$ROOT/opt/amoyfeels/feed" "$ROOT/DEBIAN"
cp -R "$STAGE/sdk/." "$ROOT/opt/amoyfeels/sdk/$VERSION/"
cp "$STAGE"/feed/*.nupkg "$ROOT/opt/amoyfeels/feed/"

cat > "$ROOT/DEBIAN/control" <<EOF
Package: $PKG
Version: $VERSION
Section: devel
Priority: optional
Architecture: all
Depends: dotnet-sdk-10.0 | dotnet-sdk
Maintainer: AmoyFeels <sdk@amoyfeels.com>
Description: AmoyFeels SDK — 2D game engine developer kit
 Engine packages (local NuGet feed), starter project and offline docs.
 Installs to /opt/amoyfeels (sdk/<version>/ + shared feed/).
EOF

cat > "$ROOT/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
PREFIX=/opt/amoyfeels
SOURCE_NAME=amoyfeels-local
TARGET_USER="${SUDO_USER:-$(logname 2>/dev/null || echo root)}"
if ! command -v dotnet >/dev/null 2>&1; then
  echo "AmoyFeels SDK files installed under $PREFIX"
  echo "  NOTE: the .NET 10 SDK was NOT found — install it, then run:"
  echo "  dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"
  exit 0
fi
LATEST_CLI="$(ls -1dt "$PREFIX"/sdk/*/cli/amoyfeels 2>/dev/null | head -n 1)"
if [ -n "$LATEST_CLI" ] && [ -x "$LATEST_CLI" ]; then
  mkdir -p /usr/local/bin 2>/dev/null || true
  ln -sf "$LATEST_CLI" /usr/local/bin/amoyfeels 2>/dev/null || true
fi
if su "$TARGET_USER" -c "dotnet nuget list source" 2>/dev/null | grep -q "$SOURCE_NAME"; then
  su "$TARGET_USER" -c "dotnet nuget update source '$SOURCE_NAME' --source '$PREFIX/feed'" >/dev/null 2>&1 \
    && echo "AmoyFeels SDK: NuGet source '$SOURCE_NAME' updated to $PREFIX/feed for $TARGET_USER" \
    || echo "AmoyFeels SDK: NuGet source '$SOURCE_NAME' already registered — verify it points to $PREFIX/feed"
elif su "$TARGET_USER" -c "dotnet nuget add source '$PREFIX/feed' --name $SOURCE_NAME" >/dev/null 2>&1; then
  echo "AmoyFeels SDK: NuGet source '$SOURCE_NAME' registered for $TARGET_USER"
else
  echo "AmoyFeels SDK: register the feed manually:"
  echo "  dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"
fi
exit 0
EOF

cat > "$ROOT/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
# Only advise — the feed + NuGet source are SHARED between installed versions.
if ! dpkg -l 'amoyfeels-sdk-*' 2>/dev/null | grep -q '^ii'; then
  rm -f /usr/local/bin/amoyfeels 2>/dev/null || true
  echo "AmoyFeels SDK: last version removed."
  echo "  Clean up the shared feed + NuGet source if you no longer need them:"
  echo "  dotnet nuget remove source amoyfeels-local"
  echo "  sudo rm -rf /opt/amoyfeels"
fi
exit 0
EOF

chmod 755 "$ROOT/DEBIAN/postinst" "$ROOT/DEBIAN/postrm"
dpkg-deb --build --root-owner-group "$ROOT" "$OUT/$PKG.deb" > /dev/null
rm -rf "$ROOT" "$STAGE"
ls -lh "$OUT/$PKG.deb" | awk '{print "artifact:", $9, "("$5")"}'
