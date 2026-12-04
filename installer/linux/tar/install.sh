#!/bin/sh
# AmoyFeels SDK installer (tarball fallback). Usage: sudo ./install.sh [version]
# Layout: $PREFIX/{sdk/<version>/, feed/}  (PREFIX=/opt/amoyfeels, or /usr/local/amoyfeels on macOS)
# Additive: never removes other versions. Idempotent feed registration.
set -e
cd "$(dirname "$0")"        # run from wherever — resolve the extracted payload
VERSION="${1:-$(cat sdk/VERSION 2>/dev/null || echo 0.1.0-sdk)}"
case "$(uname -s)" in
  Darwin) PREFIX="${PREFIX:-/usr/local/amoyfeels}" ;;
  *)      PREFIX="${PREFIX:-/opt/amoyfeels}" ;;
esac
SOURCE_NAME=amoyfeels-local

mkdir -p "$PREFIX/sdk/$VERSION" "$PREFIX/feed"
cp -R sdk/. "$PREFIX/sdk/$VERSION/"
cp feed/*.nupkg "$PREFIX/feed/"

if command -v dotnet >/dev/null 2>&1; then
  if dotnet nuget list source 2>/dev/null | grep -q "$SOURCE_NAME"; then
    echo "NuGet source '$SOURCE_NAME' already registered — left as is"
  elif dotnet nuget add source "$PREFIX/feed" --name "$SOURCE_NAME" >/dev/null 2>&1; then
    echo "NuGet source '$SOURCE_NAME' registered"
  else
    echo "register manually:  dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"
  fi
else
  echo "NOTE: .NET 10 SDK not found — install it, then:"
  echo "  dotnet nuget add source $PREFIX/feed --name $SOURCE_NAME"
fi
echo "AmoyFeels SDK $VERSION installed under $PREFIX (sdk/$VERSION/ + shared feed/)"
echo "starter: $PREFIX/sdk/$VERSION/starter — docs: $PREFIX/sdk/$VERSION/docs"
