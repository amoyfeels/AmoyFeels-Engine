#!/usr/bin/env bash
# publish-matrix.sh — hardened (or plain) Release publish for one RID.
#
#   ./build/publish-matrix.sh [--rid <rid>] [--project <csproj>] [--out <dir>]
#                                    [--no-hardened]
#
# RID defaults to the HOST rid. Supported matrix (user-confirmed):
#   osx-arm64   (macOS Apple silicon ONLY)
#   win-x64 win-arm64
#   linux-x64 linux-arm64
#
# CROSS-COMPILATION REALITY (honest): NativeAOT compiles with the platform's own
# toolchain, so a RID must be built ON its OS. Same-OS cross-arch (win-x64 host ->
# win-arm64 target) works when the arm64 toolset is installed; cross-OS does not.
# The CI workflow therefore runs this script natively on each runner.
#
# Hardening: see Hardening.props + docs/customer/INSTALL.md. On macOS, binary
# signing/notarization is applied afterwards by make-app-bundle.sh when the APPLE_*
# env vars are present (otherwise the artifact is unsigned + a warning is printed).
set -e
cd "$(dirname "$0")/.."          # repo root

RID=""
PROJECT="src/AmoyFeels.DemoGame/AmoyFeels.DemoGame.csproj"
OUT=""
HARDENED=true

while [ $# -gt 0 ]; do
  case "$1" in
    --rid)      RID="$2"; shift 2 ;;
    --project)  PROJECT="$2"; shift 2 ;;
    --out)      OUT="$2"; shift 2 ;;
    --no-hardened) HARDENED=false; shift ;;
    *) echo "unknown arg: $1" >&2; exit 2 ;;
  esac
done

HOST_RID="$(dotnet --info | grep -m1 RID | awk '{print $2}')"
[ -z "$HOST_RID" ] && HOST_RID="osx-arm64"
RID="${RID:-$HOST_RID}"
OUT="${OUT:-_publish/$RID}"
mkdir -p "$OUT"

case "$RID" in
  osx-arm64|win-x64|win-arm64|linux-x64|linux-arm64) ;;
  *) echo "unsupported RID '$RID' (matrix: osx-arm64 win-x64 win-arm64 linux-x64 linux-arm64)" >&2; exit 2 ;;
esac

if [ "$RID" != "$HOST_RID" ]; then
  echo "WARN: cross-publish $HOST_RID -> $RID requested. NativeAOT needs the target"
  echo "      platform toolchain; same-OS cross-arch works, cross-OS does not."
fi

PROPS_ARGS=()
if [ "$HARDENED" = true ]; then
  PROPS_ARGS+=(-p:AmoyFeelsHardened=true
               "-p:CustomAfterMicrosoftCommonProps=$PWD/build/Hardening.props")
  echo "publishing $PROJECT -> $OUT  (RID=$RID, HARDENED)"
else
  echo "publishing $PROJECT -> $OUT  (RID=$RID, plain Release)"
fi

dotnet publish "$PROJECT" -c Release -r "$RID" --self-contained true \
  "${PROPS_ARGS[@]}" -o "$OUT" --nologo

# Third-party natives travel BESIDE the binary: NativeAOT's self-contained publish
# does not embed OS shared libraries, and NuGet runtimes/<rid>/native assets are not
# guaranteed to be copied by publish on every OS (CI: DllNotFoundException). Sources,
# first-wins: repo-vendored native/<rid>/ (see RELEASING.md §4 consume loop), then every
# NuGet runtimes/<rid>/native dir. We ship a safe SUPERSET — the AOT binary loads only
# what it references; trim manually if artifact size matters.
shopt -s nullglob
NUGET_ROOT="${NUGET_PACKAGES:-$HOME/.nuget/packages}"
COPIED=0
for d in "native/$RID" "native/$RID/native" "$NUGET_ROOT"/*/*/runtimes/"$RID"/native; do
  [ -d "$d" ] || continue
  for f in "$d"/*.so "$d"/*.so.* "$d"/*.dylib "$d"/*.dll; do
    [ -f "$f" ] || continue
    if [ ! -e "$OUT/${f##*/}" ]; then
      cp "$f" "$OUT/" && COPIED=$((COPIED+1))
    fi
  done
done
if [ "$COPIED" -gt 0 ]; then
  echo "natives:   $COPIED library file(s) copied beside the binary"
else
  echo "WARN: no third-party natives found for $RID — game would rely on system libs"
  echo "      (build/with-natives.sh --check; RELEASING.md §4 documents the consume loop)"
fi

echo ""
echo "artifact: $(ls -1 "$OUT" | head -5 | tr '\n' ' ')"
# Portable executable probe (find -perm +111 is BSD-only and errors on GNU find).
BIN=""
for f in "$OUT"/*; do
  [ -f "$f" ] && [ -x "$f" ] || continue
  case "$f" in
    *.dylib|*.so|*.so.*|*.pdb|*.dSYM) continue ;;
  esac
  BIN="$f"; break
done
[ -n "$BIN" ] && echo "binary:   $BIN"
if [ "$RID" = "osx-arm64" ] && [ -n "$BIN" ]; then
  file "$BIN" | sed 's/^/verify:   /'
  if [ -n "$APPLE_SIGNING_IDENTITY" ]; then
    echo "macOS signing: run build/make-app-bundle.sh on this binary"
  else
    echo "WARN: APPLE_SIGNING_IDENTITY not set — binary ships UNSIGNED (dev only)."
  fi
fi
