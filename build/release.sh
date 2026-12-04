#!/bin/zsh
# release.sh — prepare an engine release tag LOCALLY. This script never pushes.
#
#   ./engine/build/release.sh <version> [--smoke] [--dry-run]
#
#   --smoke    run the headless smoke gate before tagging (recommended)
#   --dry-run  print exactly what would happen, change nothing
#
# The annotated tag message is the CHANGELOG.md section for <version>.
set -e
cd "$(dirname "$0")/../.."          # repo root

VERSION="${1:?usage: release.sh <version> [--smoke] [--dry-run]}"
shift || true
SMOKE=false
DRY=false
for a in "$@"; do
  case "$a" in
    --smoke)   SMOKE=true ;;
    --dry-run) DRY=true ;;
    *) echo "unknown option: $a" >&2; exit 2 ;;
  esac
done

echo "== release.sh $VERSION"
echo "branch: $(git branch --show-current)   (sanity: this must be YOUR release branch)"

# ---- 1. the changelog must document this version -------------------------
SECTION=$(awk -v v="$VERSION" '
  $0 ~ "^## \\[" v "\\]" { f=1; next }
  /^## \[/ && f { exit }
  f { print }
' engine/CHANGELOG.md)
if [ -z "$SECTION" ]; then
  echo "ERROR: no '## [$VERSION]' section in engine/CHANGELOG.md — write it first." >&2
  exit 1
fi
echo "changelog: found '## [$VERSION]' section ($(printf '%s' "$SECTION" | wc -l | tr -d ' ') lines)"

# ---- 2. tree cleanliness (warn only — build outputs are expected) --------
DIRTY=$(git status --porcelain | grep -v -E '^\?\? engine/_(publish|installer|nupkgs|release)/' | grep -v -E '^\?\? engine/panel-ui/(node_modules|dist)/' || true)
if [ -n "$DIRTY" ]; then
  echo "WARN: tracked/unexpected changes present:"
  echo "$DIRTY" | head -10
  echo "(continue anyway? this script does not block on it)"
fi

# ---- 3. optional smoke gate ---------------------------------------------
SMOKES=(CoreEcsSmoke AssetsPhysicsSmoke PacksSmoke NetSmoke InputSmoke \
        TextStorySmoke AudioSmoke MusicSmoke SaveSmoke UISmoke TimeSmoke \
        CrashLogSmoke PermissionsSmoke TilemapSmoke AnimateSmoke TweenSmoke \
        FeelSmoke MaterialSmoke SettingsSmoke JobsSmoke PathfindingSmoke \
        GameLinkSmoke PanelSmoke)
if $SMOKE; then
  echo "== smoke gate (${#SMOKES[@]} headless smokes)"
  fails=0
  for s in "${SMOKES[@]}"; do
    if dotnet run "engine/smoke/$s.cs" > /tmp/release-smoke.log 2>&1; then
      echo "   ok   $s"
    else
      echo "   FAIL $s (see /tmp/release-smoke.log)"
      fails=$((fails+1))
    fi
  done
  if [ "$fails" -ne 0 ]; then
    echo "ERROR: $fails smoke(s) failed — not tagging." >&2
    exit 1
  fi
  echo "smoke gate: all green"
else
  echo "smoke gate SKIPPED (run with --smoke, or the manual list in RELEASING.md §2)"
fi

# ---- 4. annotated tag (local!) ------------------------------------------
TAG="v$VERSION"
if git rev-parse "$TAG" >/dev/null 2>&1; then
  echo "ERROR: tag $TAG already exists." >&2
  exit 1
fi
if $DRY; then
  echo "== dry-run: would create tag $TAG with message:"
  echo "$SECTION" | head -5
  echo "   ..."
else
  printf '%s\n' "$SECTION" | git tag -a "$TAG" -F -
  echo "== created local tag $TAG"
fi

echo ""
echo "next (YOUR call — nothing was pushed):"
echo "  git push origin $TAG"
echo "  ./engine/build/pack.sh $VERSION engine/_nupkgs"
echo "  ./engine/build/publish-matrix.sh --rid <rid>   # per-OS, see RELEASING.md §4"
echo "  ./engine/installer/... $VERSION engine/_installer"
echo "  ./engine/build/collect-release.sh $VERSION"
