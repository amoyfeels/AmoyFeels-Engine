#!/usr/bin/env bash
# gauntlet.sh — the canonical full smoke run with explicit crash detection.
#
# WHY THIS EXISTS (learned the hard way, 2026-12-06):
#  (1) `dotnet run smoke/cpu/X.cs` caches per FILE NAME and does not track
#      project-reference changes — after engine edits, long-lived smoke files can
#      silently run STALE engine code. Touching the smoke files fixes it. (Do not
#      remove the touch.)
#  (2) A crash must be DETECTED AND LABELED, not just "no OK line". Exit codes are
#      authoritative: Check() throws -> rc != 0; a native crash dies on a signal
#      (128+signum through the shell: 134 SIGABRT, 139 SIGSEGV). The verdict is
#      PASS only when rc == 0 AND the smoke printed its OK marker.
#
#   ./build/gauntlet.sh                                  # all auto-exit smokes (cpu + gpu)
#   ./build/gauntlet.sh --cpu                            # headless CPU smokes only
#   ./build/gauntlet.sh --gpu                            # GPU/window smokes only
#   SMOKES="smoke/cpu/PickSmoke.cs" ./build/gauntlet.sh  # a subset
#
# Verdicts: PASS | FAIL(no-OK) | CRASH | TIMEOUT | FAIL(rc=N)
set -u
cd "$(dirname "$0")/.."

shopt -s nullglob
MODE="${1:-all}"
case "$MODE" in
  --cpu) DEFAULT_SMOKES=(smoke/cpu/*.cs) ;;
  --gpu) DEFAULT_SMOKES=(smoke/gpu/*.cs) ;;
  all|--all|"") DEFAULT_SMOKES=(smoke/cpu/*.cs smoke/gpu/*.cs) ;;
  *) echo "usage: gauntlet.sh [--cpu|--gpu|--all]" >&2; exit 2 ;;
esac

# the stale-cache remedy — do NOT remove
touch smoke/cpu/*.cs smoke/gpu/*.cs

DIAG_DIR="$HOME/Library/Logs/DiagnosticReports"
diag_snapshot() { ls -t "$DIAG_DIR" 2>/dev/null | head -5; }

if [ -n "${SMOKES:-}" ]; then
  # shellcheck disable=SC2206
  TARGETS=($SMOKES)
else
  TARGETS=("${DEFAULT_SMOKES[@]}")
fi

pass=0; fail=0
declare -a failures
for f in "${TARGETS[@]}"; do
  s=$(basename "$f" .cs)
  case "$s" in
    Render2DSmoke|RenderTriangleSmoke)  # interactive windowed pair (RELEASING.md)
      continue ;;
  esac
  out=$(timeout 120 bash ./build/with-natives.sh dotnet run "$f" 2>&1)
  rc=$?
  last=$(printf '%s\n' "$out" | tail -1)

  verdict="PASS"
  if [ "$rc" -eq 124 ]; then
    verdict="TIMEOUT"
  elif [ "$rc" -ge 128 ]; then
    sig=$((rc - 128))
    case "$sig" in
      6)  verdict="CRASH(SIGABRT: unhandled exception or runtime abort)" ;;
      11) verdict="CRASH(SIGSEGV: native fault)" ;;
      *)  verdict="CRASH(signal $sig)" ;;
    esac
  elif [ "$rc" -ne 0 ]; then
    verdict="FAIL(rc=$rc)"
  elif ! printf '%s' "$last" | grep -q "OK"; then
    verdict="FAIL(no-OK marker — exited 0 but printed no OK)"
  fi

  if [ "$verdict" = "PASS" ]; then
    pass=$((pass+1)); echo "PASS $s"
  else
    fail=$((fail+1)); failures+=("$s: $verdict")
    echo "FAIL $s — $verdict"
    printf '%s\n' "$out" | tail -3 | sed 's/^/     | /'
    # crash evidence the OS/our CrashLog may have left behind
    for d in crash-reports "$DIAG_DIR"; do
      [ -d "$d" ] || continue
      fresh=$(find "$d" -newermt '-3 minutes' -type f 2>/dev/null | head -3)
      [ -n "$fresh" ] && printf '%s\n' "$fresh" | sed 's/^/     evidence: /'
    done
  fi
done

echo "gauntlet: pass=$pass fail=$fail"
if [ "$fail" -ne 0 ]; then
  printf '%s\n' "${failures[@]}" | sed 's/^/  verdict: /'
  exit 1
fi
