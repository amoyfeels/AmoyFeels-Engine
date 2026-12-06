#!/usr/bin/env bash
# check-pack-list.sh — the pack-allowlist drift gate.
#
# The PACKAGES allowlist in build/pack.sh has silently missed a new public
# package TWICE (Pathfinding, GameLink) because docs and allowlist evolved
# separately. This script makes that impossible to ship: it cross-checks the
# allowlist against the documented public set in docs/guides/VERSIONING.md
# and FAILS on any drift.
#
# Usage: ./build/check-pack-list.sh          (exit 0 = in sync, 1 = drift)
set -e
cd "$(dirname "$0")/.."   # repo root

# 1. The allowlist from pack.sh
PACK=$(sed -n '/^PACKAGES=(/,/^)/p' build/pack.sh | grep -oE 'AmoyFeels\.[A-Za-z0-9]+' | sort -u)

# 2. The documented public set (VERSIONING.md), minus the documented non-packages
DOC=$(grep -oE 'AmoyFeels\.[A-Za-z0-9]+' docs/guides/VERSIONING.md | sort -u \
      | grep -vE '^AmoyFeels\.(DemoGame|Panel|VulkanMac|Editor(\.Panel)?)$')

# 3. Compare both ways
fail=0
for p in $PACK; do
  echo "$DOC" | grep -qx "$p" || { echo "DRIFT: $p is packed but not documented public (VERSIONING.md)"; fail=1; }
done
for d in $DOC; do
  echo "$PACK" | grep -qx "$d" || { echo "DRIFT: $d is documented public but MISSING from pack.sh PACKAGES"; fail=1; }
done

count=$(echo "$PACK" | grep -c .)
echo "check-pack-list: $count packed, $(echo "$DOC" | grep -c .) documented"
if [ "$count" -ne 26 ]; then
  echo "DRIFT: expected 26 public packages, allowlist has $count"
  fail=1
fi
[ "$fail" -eq 0 ] && echo "check-pack-list OK" || echo "check-pack-list FAILED"
exit $fail
