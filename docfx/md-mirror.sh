#!/bin/zsh
# Publish the agent-friendly Markdown mirror alongside the HTML site.
# Site build order:  dotnet tool run docfx && ./pretty-links.sh && ./md-mirror.sh
set -e
cd "$(dirname "$0")"
python3 md_mirror.py
