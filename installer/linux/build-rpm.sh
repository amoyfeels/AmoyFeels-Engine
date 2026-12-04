#!/bin/zsh
# build-rpm.sh — build the Linux .rpm SDK installer via fpm (Fedora/RHEL/openSUSE).
#
#   ./engine/installer/linux/build-rpm.sh [version] [out-dir]
#
# Same layout as the .deb: /opt/amoyfeels/{sdk/<version>/, feed/}. Requires `fpm`
# (gem install fpm) — the CI workflow installs it. Package name is version-stamped
# (amoyfeels-sdk-<version>) for per-version removal:  sudo rpm -e amoyfeels-sdk-<version>
set -e
cd "$(dirname "$0")/../../.."        # repo root

VERSION="${1:-0.1.0-sdk}"
OUT="${2:-engine/_installer}"
mkdir -p "$OUT"

command -v fpm > /dev/null || { echo "ERROR: fpm not found (gem install fpm) — CI builds this" >&2; exit 1; }

STAGE="$OUT/.stage-rpm"
./engine/installer/stage-payload.sh "$STAGE" "$VERSION"

ROOT="$OUT/.rpm-$VERSION"
rm -rf "$ROOT"
mkdir -p "$ROOT/opt/amoyfeels/sdk/$VERSION" "$ROOT/opt/amoyfeels/feed"
rsync -a "$STAGE/sdk/" "$ROOT/opt/amoyfeels/sdk/$VERSION/"
cp "$STAGE"/feed/*.nupkg "$ROOT/opt/amoyfeels/feed/"

# Registration + cleanup scripts (same policy as the .deb: shared feed, additive).
mkdir -p "$ROOT/tmp"
cat > "$ROOT/tmp/amoyfeels-postinst.sh" <<'EOF'
#!/bin/sh
PREFIX=/opt/amoyfeels; SOURCE_NAME=amoyfeels-local
TARGET_USER="${SUDO_USER:-$(logname 2>/dev/null || echo root)}"
if ! command -v dotnet >/dev/null 2>&1; then
  echo "AmoyFeels SDK installed under $PREFIX — install the .NET 10 SDK, then:"
  echo "  dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"; exit 0
fi
if su "$TARGET_USER" -c "dotnet nuget list source" 2>/dev/null | grep -q "$SOURCE_NAME"; then
  echo "AmoyFeels SDK: NuGet source '$SOURCE_NAME' already registered — left as is"
elif su "$TARGET_USER" -c "dotnet nuget add source '$PREFIX/feed' --name $SOURCE_NAME" >/dev/null 2>&1; then
  echo "AmoyFeels SDK: NuGet source '$SOURCE_NAME' registered for $TARGET_USER"
else
  echo "AmoyFeels SDK: register manually: dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"
fi
exit 0
EOF

fpm -s dir -t rpm -n "amoyfeels-sdk-$VERSION" -v "$VERSION" \
  --description "AmoyFeels SDK — 2D game engine developer kit" \
  --maintainer "AmoyFeels <sdk@amoyfeels.com>" \
  --after-install "$ROOT/tmp/amoyfeels-postinst.sh" \
  -C "$ROOT" -p "$OUT/amoyfeels-sdk-$VERSION.rpm" \
  opt/amoyfeels > /dev/null

rm -rf "$ROOT" "$STAGE"
ls -lh "$OUT/amoyfeels-sdk-$VERSION.rpm" | awk '{print "artifact:", $9, "("$5")"}'
