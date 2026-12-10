#!/usr/bin/env bash
# Generate a film-length, very low bitrate test video so Radarr/Sonarr do not treat it as a sample.
# Usage: gen-film.sh <output.mkv> <minutes> "<label>"
set -euo pipefail
OUT="$1"; MIN="$2"; LABEL="${3:-test film}"
FONT="${FONT:-$(fc-match -f '%{file}' 'DejaVu Sans:bold')}"
SECS=$((MIN * 60))
mkdir -p "$(dirname "$OUT")"
ffmpeg -hide_banner -loglevel error -y \
  -f lavfi -i "color=c=0x203040:s=640x360:r=2:d=${SECS}" \
  -f lavfi -i "anullsrc=r=48000:cl=stereo" \
  -vf "drawtext=fontfile=${FONT}:text='${LABEL//\'/}':fontcolor=white:fontsize=36:x=(w-text_w)/2:y=(h-text_h)/2" \
  -t "$SECS" -c:v libx264 -preset ultrafast -tune stillimage -g 600 -pix_fmt yuv420p \
  -c:a aac -b:a 8k -shortest "$OUT"
