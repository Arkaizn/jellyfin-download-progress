#!/usr/bin/env bash
# Start the throwaway test stack. Creates the data folders first, so Docker does not create them as root.
set -euo pipefail
cd "$(dirname "$0")"
mkdir -p data/{jellyfin/config,jellyfin/cache,seerr,radarr,sonarr,sabnzbd,qbittorrent,seeder,fakes,catcher,cache} \
  data/media/{movies,anime-movies,shows,anime-shows,placeholders/movies,placeholders/shows,downloads}
./tls.sh                   # test CA + catcher certificate (HTTPS webhook target)
docker compose up -d jellyfin seerr radarr sonarr catcher
python3 -I bootstrap.py   # also starts fakes, seeder, sabnzbd, qbittorrent after writing their configs
