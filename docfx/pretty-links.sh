#!/bin/zsh
# Strip ".html" from internal hrefs in the generated DocFX site (pretty URLs).
# Safe because the production file server resolves extensionless paths
# (try_files {path} {path}.html {path}/index.html). Absolute URLs (containing ":")
# are left untouched. Run AFTER `dotnet tool run docfx`, before deploy.
set -e
cd "$(dirname "$0")/../_site"
find . -name '*.html' -print0 | xargs -0 sed -i '' -E 's/href="([^":]*)\.html(#[^"]*)?"/href="\1\2"/g'
# Advertise each page's Markdown twin in its <head> (agent discovery):
# <link rel="alternate" type="text/markdown" href="<page>.md">
for f in $(find . -name '*.html'); do
  twin="${f%.html}.md"
  [ -f "$twin" ] && sed -i '' "s|<head>|<head><link rel=\"alternate\" type=\"text/markdown\" href=\"$(basename "$twin")\">|" "$f"
done
echo "pretty-links: .html stripped from internal hrefs; markdown alternates advertised"
