#!/usr/bin/env bash
# legacy-redirects.sh — the docs guides section was renamed at the source (and its
# published URLs moved from the old /articles/ section to /guides/). Old links stay
# alive via tiny static redirect stubs (meta-refresh + canonical). Chain:
#   dotnet tool run docfx && ./md-mirror.sh && ./pretty-links.sh && ./legacy-redirects.sh
set -e
cd "$(dirname "$0")/../_site"
mkdir -p articles
count=0
for f in guides/*.html; do
  name=$(basename "$f" .html)
  cat > "articles/$name.html" <<EOF
<!doctype html><html><head><meta charset="utf-8">
<meta http-equiv="refresh" content="0; url=../guides/$name.html">
<link rel="canonical" href="https://engine.amoyfeels.com/guides/$name.html">
<title>moved to /guides/$name</title></head>
<body><p>This page moved to <a href="../guides/$name.html">/guides/$name</a>.</p></body></html>
EOF
  count=$((count+1))
done
for f in guides/*.md; do
  name=$(basename "$f" .md)
  printf '# moved\n\nThis page moved to ../guides/%s.md (https://engine.amoyfeels.com/guides/%s)\n' "$name" "$name" > "articles/$name.md"
  count=$((count+1))
done
echo "legacy-redirects: $count stubs -> /guides/"
# section landing: /guides/ itself lands on Getting Started (the nav's Guides link)
if [ ! -f guides/index.html ]; then
  cat > guides/index.html <<EOF
<!doctype html><html><head><meta charset="utf-8">
<meta http-equiv="refresh" content="0; url=GETTING-STARTED.html">
<link rel="canonical" href="https://engine.amoyfeels.com/guides/GETTING-STARTED.html">
<title>AmoyFeels Guides</title></head>
<body><p>Guides: <a href="GETTING-STARTED.html">Getting Started</a>.</p></body></html>
EOF
  echo "legacy-redirects: /guides/ landing -> GETTING-STARTED"
fi
