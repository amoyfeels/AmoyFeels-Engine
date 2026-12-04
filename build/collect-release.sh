#!/bin/zsh
# collect-release.sh <version> — gather release artifacts into
# engine/_release/<version>/ with a SHA256SUMS manifest.
#
# Absent artifacts are skipped WITH A NOTE (e.g. MSI on a macOS machine) so the
# release inventory is honest about which platform produced what.
set -e
setopt null_glob        # absent artifact globs expand to nothing -> honest notes, no crash
cd "$(dirname "$0")/../.."          # repo root

VERSION="${1:?usage: collect-release.sh <version>}"
DEST="engine/_release/$VERSION"
mkdir -p "$DEST"
echo "== collect-release.sh $VERSION -> $DEST"

gather() {                          # gather <file...> <label>
  local label="${@: -1}"
  local found=0
  for f in "${@:1:$#-1}"; do
    if [ -e "$f" ]; then
      if [ -d "$f" ]; then
        local zip="$DEST/$(basename "$f").zip"
        (cd "$(dirname "$f")" && zip -qr "$OLDPWD/$zip" "$(basename "$f")")
        echo "  + $(basename "$f").zip (zipped dir)"
      else
        cp "$f" "$DEST/"
        echo "  + $(basename "$f")  ($(wc -c < "$f" | tr -d ' ') bytes)"
      fi
      found=1
    fi
  done
  [ "$found" -eq 0 ] && echo "  - none of: $label  (not built on this machine?)"
  return 0
}

gather engine/_nupkgs/*.nupkg                       "NuGet packages (engine/_nupkgs)"
gather engine/_publish/osx-arm64/*.app              "macOS .app bundle"
gather engine/_publish/osx-arm64/AmoyFeels.DemoGame "published game binary (osx-arm64)"
gather engine/_publish/win-x64/*                    "win-x64 publish output"
gather engine/_publish/win-arm64/*                  "win-arm64 publish output"
gather engine/_publish/linux-x64/*                  "linux-x64 publish output"
gather engine/_publish/linux-arm64/*                "linux-arm64 publish output"
gather engine/_installer/*.pkg                      "macOS SDK installer"
gather engine/_installer/*.msi                      "Windows SDK installer"
gather engine/_installer/*.deb                      "Linux .deb installer"
gather engine/_installer/*.rpm                      "Linux .rpm installer"
gather engine/_installer/*.tar.gz                   "portable tarball"

# ---- manifest ------------------------------------------------------------
(cd "$DEST" && rm -f SHA256SUMS && \
  if command -v shasum >/dev/null 2>&1; then
    shasum -a 256 $(ls | grep -v '^SHA256SUMS$') > SHA256SUMS
  else
    sha256sum $(ls | grep -v '^SHA256SUMS$') > SHA256SUMS
  fi)

echo ""
echo "== inventory $DEST"
ls -lh "$DEST" | awk 'NR>1 {printf "  %-46s %s\n", $9, $5}'
echo ""
echo "SHA256SUMS covers $(grep -c '' "$DEST/SHA256SUMS") file(s). Ship this folder with the release."
