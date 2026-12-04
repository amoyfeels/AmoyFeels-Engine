#!/bin/sh
# Remove ONE installed SDK version (tarball install). Usage: sudo ./uninstall.sh [version]
# The shared feed keeps other versions' packages; source cleanup only when it is
# the last version (and only with your confirmation-by-action).
set -e
cd "$(dirname "$0")" 2>/dev/null || true    # best-effort: resolve the payload dir
VERSION="${1:-$(cat sdk/VERSION 2>/dev/null || echo 0.1.0-sdk)}"
case "$(uname -s)" in
  Darwin) PREFIX="${PREFIX:-/usr/local/amoyfeels}" ;;
  *)      PREFIX="${PREFIX:-/opt/amoyfeels}" ;;
esac

rm -rf "$PREFIX/sdk/$VERSION"
echo "removed $PREFIX/sdk/$VERSION"
if [ -z "$(ls -A "$PREFIX/sdk" 2>/dev/null)" ]; then
  echo "last version removed. If you no longer need the shared feed:"
  echo "  dotnet nuget remove source amoyfeels-local"
  echo "  sudo rm -rf $PREFIX"
else
  echo "other versions remain in $PREFIX/sdk — feed + NuGet source kept"
fi
