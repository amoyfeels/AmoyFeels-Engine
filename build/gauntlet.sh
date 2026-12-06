#!/usr/bin/env bash
# gauntlet.sh — the canonical full smoke run.
#
# WHY THIS EXISTS (learned the hard way, 2026-12-06): `dotnet run smoke/X.cs`
# caches per FILE NAME and does not track project-reference changes — after an
# engine source edit, a long-lived smoke file can silently execute STALE engine
# code (it produced a phantom "KosmicKrisp color bug" once). Touching the smoke
# files invalidates that cache. This script always touches first.
#
#   ./build/gauntlet.sh            # all auto-exit smokes + selftest summary
#   SMOKES="smoke/PickSmoke.cs" ./build/gauntlet.sh   # a subset
set -e
cd "$(dirname "$0")/.."

# the stale-cache remedy — do NOT remove
touch smoke/*.cs

pass=0; fail=0
for f in ${SMOKES:-smoke/*.cs}; do
  s=$(basename "$f" .cs)
  case "$s" in
    Render2DSmoke|RenderTriangleSmoke)  # interactive windowed pair (RELEASING.md)
      continue ;;
  esac
  out=$(timeout 120 bash ./build/with-natives.sh dotnet run "$f" 2>&1 | tail -1) || true
  if echo "$out" | grep -qE "OK"; then
    pass=$((pass+1)); echo "PASS $s"
  else
    fail=$((fail+1)); echo "FAIL $s: $out"
  fi
done
echo "gauntlet: pass=$pass fail=$fail"
[ "$fail" -eq 0 ] || exit 1
