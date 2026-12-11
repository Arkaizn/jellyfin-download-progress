#!/usr/bin/env bash
# Install the plugins Download Progress must live next to into the Docker TEST Jellyfin (test/stack), then restart
# it: Jellyfin Enhanced (its download switches overlap ours) and Home Screen Sections (another home row).
# Never use this against a real server.
set -euo pipefail
cd "$(dirname "$0")/.."
STACK=test/stack
PLUGINS="$STACK/data/jellyfin/config/plugins"
CACHE="$STACK/data/cache"
mkdir -p "$PLUGINS" "$CACHE"

install_zip() { # folder url
  local dir="$PLUGINS/$1" zip="$CACHE/$(basename "$2")"
  [ -f "$zip" ] || curl -fsSLo "$zip" "$2"
  [ -d "$dir" ] && return
  mkdir -p "$dir"
  unzip -qo "$zip" -d "$dir"
}

install_zip "Jellyfin Enhanced_12.19.0.0" \
  https://github.com/n00bcodr/Jellyfin-Enhanced/releases/download/12.19.0.0/Jellyfin.Plugin.JellyfinEnhanced_12.0.0.zip
install_zip "Home Screen Sections_3.0.4.0" \
  https://github.com/IAmParadox27/jellyfin-plugin-home-sections/releases/download/3.0.4.0/Release-12.4.0.zip

docker compose -f "$STACK/docker-compose.yml" restart jellyfin >/dev/null
for _ in $(seq 1 90); do
  curl -fs http://localhost:18096/System/Info/Public >/dev/null 2>&1 && break
  sleep 1
done
echo "test Jellyfin restarted with Jellyfin Enhanced and Home Screen Sections"
