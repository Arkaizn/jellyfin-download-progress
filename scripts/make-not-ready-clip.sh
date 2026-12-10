#!/usr/bin/env bash
# Generates the short "Not ready yet" clip that a placeholder plays.
# Output: src/Jellyfin.Plugin.DownloadProgress/Assets/not-ready.mp4 (H.264 + AAC, plays in every Jellyfin client).
set -euo pipefail
cd "$(dirname "$0")/.."
FONT="${FONT:-$(fc-match -f '%{file}' 'DejaVu Sans:bold')}"
OUT="src/Jellyfin.Plugin.DownloadProgress/Assets/not-ready.mp4"
ffmpeg -hide_banner -loglevel error -y \
  -f lavfi -i "color=c=0x101010:s=1280x720:r=24:d=8" \
  -f lavfi -i "anullsrc=r=48000:cl=stereo" \
  -vf "drawtext=fontfile=${FONT}:text='Not ready yet':fontcolor=white:fontsize=72:x=(w-text_w)/2:y=(h-text_h)/2-50,\
drawtext=fontfile=${FONT}:text='Still downloading. Check the Downloads page.':fontcolor=0xbbbbbb:fontsize=36:x=(w-text_w)/2:y=(h-text_h)/2+50" \
  -t 8 -c:v libx264 -preset slow -crf 30 -tune stillimage -pix_fmt yuv420p -profile:v main \
  -c:a aac -b:a 32k -shortest -movflags +faststart "$OUT"
ls -l "$OUT"
