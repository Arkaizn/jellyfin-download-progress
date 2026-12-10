#!/usr/bin/env bash
# Create the fake releases the probes and e2e tests use (test videos, free titles only). Idempotent by --id.
set -euo pipefail
cd "$(dirname "$0")"
add() { docker compose exec -T fakes python -s -m jdpfakes.release add "$@" >/dev/null && echo "release $2 $4"; }
have() { docker compose exec -T fakes python -s -m jdpfakes.release list | grep -q "\"id\": \"$1\""; }
rel() { local id="$1"; shift; have "$id" || add --id "$id" "$@"; }

rel tos-nzb        --media movie --title "Tears of Steel" --year 2012 --tmdbid 133701 --imdbid tt2285752 --kind nzb --size-mb 60
rel cosmos-repair  --media movie --title "Cosmos Laundromat" --year 2015 --tmdbid 358332 --imdbid tt4957236 --kind nzb --size-mb 60 --damage repair
rel ed-torrent     --media movie --title "Elephants Dream" --year 2006 --tmdbid 9761 --imdbid tt0807840 --kind torrent --size-mb 60
rel agent-nzb      --media movie --title "Agent 327 Operation Barbershop" --year 2017 --tmdbid 457784 --imdbid tt6914802 --kind nzb --size-mb 40
rel agent-torrent  --media movie --title "Agent 327 Operation Barbershop" --year 2017 --tmdbid 457784 --imdbid tt6914802 --kind torrent --size-mb 40 --quality 720p
rel gh-fail        --media movie --title "Glass Half" --year 2015 --tmdbid 420577 --imdbid tt5243642 --kind nzb --size-mb 40 --damage fail
rel sprite-slow    --media movie --title "Sprite Fright" --year 2024 --tmdbid 891761 --kind nzb --size-mb 80 --slow-unpack
rel bbb-sample     --media movie --title "Big Buck Bunny" --year 2008 --tmdbid 10378 --kind nzb --size-mb 20 --minutes 1
rel po-e03         --media tv --title "Pioneer One" --year 2010 --tvdbid 170551 --season 1 --episode 3 --kind nzb --size-mb 30
rel po-e04         --media tv --title "Pioneer One" --year 2010 --tvdbid 170551 --season 1 --episode 4 --kind nzb --size-mb 30
rel po-e05         --media tv --title "Pioneer One" --year 2010 --tvdbid 170551 --season 1 --episode 5 --kind torrent --size-mb 30
rel po-s01-pack    --media tv --title "Pioneer One" --year 2010 --tvdbid 170551 --season 1 --kind nzb --size-mb 60 --pack-episodes 6 --hidden
