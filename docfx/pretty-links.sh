#!/bin/zsh
# Strip ".html" from internal hrefs in the generated DocFX site (pretty URLs).
# Safe because the production file server resolves extensionless paths
# (try_files {path} {path}.html {path}/index.html). Absolute URLs (containing ":")
# are left untouched. Run AFTER `dotnet tool run docfx`, before deploy.
set -e
cd "$(dirname "$0")/../_site"
find . -name '*.html' -print0 | xargs -0 sed -i '' -E 's/href="([^":]*)\.html(#[^"]*)?"/href="\1\2"/g'
echo "pretty-links: .html stripped from internal hrefs"
