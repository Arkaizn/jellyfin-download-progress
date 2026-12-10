#!/usr/bin/env bash
# Build the plugin and install it, plus File Transformation and Plugin Pages, into the Docker TEST
# Jellyfin (test/stack). Never use this against a real server.
set -euo pipefail
cd "$(dirname "$0")/.."
STACK=test/stack
PLUGINS="$STACK/data/jellyfin/config/plugins"
CACHE="$STACK/data/cache"
VERSION="$(grep -oP '(?<=<Version>)[^<]+' Directory.Build.props)"

scripts/build.sh build

mkdir -p "$PLUGINS" "$CACHE"
fetch_plugin() { # name repo version
  local name="$1" repo="$2" ver="$3" zip="$CACHE/$2-$3-12.4.0.zip"
  [ -f "$zip" ] || curl -fsSLo "$zip" "https://github.com/IAmParadox27/$repo/releases/download/$ver/Release-12.4.0.zip"
  if [ ! -d "$PLUGINS/${name}_$ver" ]; then
    mkdir -p "$PLUGINS/${name}_$ver"
    (cd "$PLUGINS/${name}_$ver" && unzip -qo "../../../../cache/$(basename "$zip")")
  fi
}
fetch_plugin "File Transformation" jellyfin-plugin-file-transformation 3.0.3.0
fetch_plugin "Plugin Pages" jellyfin-plugin-pages 3.0.3.0

TARGET="$PLUGINS/Download Progress_$VERSION"
rm -rf "$PLUGINS"/Download\ Progress_*
mkdir -p "$TARGET"
cp dist/plugin/Jellyfin.Plugin.DownloadProgress.dll "$TARGET/"
cat > "$TARGET/meta.json" <<META
{
  "category": "General",
  "changelog": "development build",
  "description": "Follow every request and download inside Jellyfin.",
  "guid": "dc5f335b-3705-44fb-af5a-0537c88d8b7e",
  "name": "Download Progress",
  "overview": "Follow every request and download inside Jellyfin",
  "owner": "jellyfin-download-progress",
  "targetAbi": "12.4.0.0",
  "timestamp": "$(date -u +%Y-%m-%dT%H:%M:%SZ)",
  "version": "$VERSION",
  "status": "Active",
  "autoUpdate": false,
  "assemblies": []
}
META

docker compose -f "$STACK/docker-compose.yml" restart jellyfin >/dev/null
for _ in $(seq 1 90); do
  curl -fs http://localhost:18096/System/Info/Public >/dev/null 2>&1 && break
  sleep 1
done
echo "test Jellyfin restarted with Download Progress $VERSION"
