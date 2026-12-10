# Spike: placeholders, Seerr and targeted refresh (2026-12-10)

This spike answers open questions 1, 2, 3, 5 and 10 of spec 001 before any plugin code is built on
them. It ran on the throwaway Docker stack in `test/stack`, never on a real server. Scripts:
`test/spike/movie_spike.py`, `show_spike.py` and `refresh_spike.py`. Their raw JSON output
(`test/spike/out/`) is not committed.

## Versions

| Component | Version |
|---|---|
| Jellyfin | 12.4.0 (`jellyfin/jellyfin:12.4`) |
| Seerr | v3.5.2 (`seerr/seerr:v3.5.2`) |
| Radarr | 7.0.3.10918 (`lscr.io/linuxserver/radarr:7.0.3.10918-ls330`) |
| Sonarr | 4.0.20.3014 (`lscr.io/linuxserver/sonarr:4.0.20.3014-ls8`) |

The result for OQ1 depends on how Seerr's Jellyfin scanner matches items. If the reference server runs
another Seerr version, run `movie_spike.py v2` against it again.

## Result: hidden IDs (V2) is the placeholder variant

| Check | V1: full IDs (`[tmdbid-N]`, NFO uniqueid) | V2: hidden IDs (no ID, `<lockdata>`) |
|---|---|---|
| Shows in the Movies library with title, year, poster, plot | yes | yes |
| Provider IDs on the placeholder | Tmdb + Imdb | **none**, also after a full metadata refresh |
| Stream endpoint serves the "not ready" clip | yes | yes |
| Seerr status after its recently-added and full Jellyfin scans | **AVAILABLE** (too early) | **PROCESSING** (correct) |
| Seerr `MEDIA_AVAILABLE` notices while only the placeholder exists | **1** (too early) | **0** |
| Real file imported by Radarr while the placeholder still exists | 2 separate items, not merged | 2 separate items, not merged |
| After the plugin-style delete | 1 item, Seerr AVAILABLE, 1 notice in total (the early one) | 1 item, Seerr AVAILABLE, **exactly 1 notice, at the real import** |

**Why V1 fails:** Seerr's Jellyfin scanner (`server/lib/scanners/jellyfin/index.ts` in v3.5.2) reads
`ProviderIds.Tmdb` (or Imdb/Tvdb/AniDB) of every library item and marks the matching request
available when the item has media sources. A placeholder with IDs therefore looks exactly like the
real film.

**Why V2 works:** with no provider IDs Seerr cannot match the item and skips it. `<lockdata>true</lockdata>`
in the NFO stops Jellyfin from identifying the folder by name, so the IDs stay absent. The title, year,
plot and local `poster.jpg` still come from the NFO and the folder.

**Consequence for the plugin:** placeholders never carry provider IDs. The plugin knows its
placeholders by path and marker, not by ID. It finds the real item by TMDB/TVDB ID, which Jellyfin adds
to the real item on import (Radarr/Sonarr's default folder names were enough for Jellyfin to identify
them). The provider-ID lookup must still exclude the placeholder paths, as the plan says.

## OQ2: show placeholders work (V2)

- A series placeholder (`tvshow.nfo` with `<lockdata>`, `poster.jpg`, `Season 01/<Title> S01E01.mp4`
  with an episode NFO) in a second path of the Shows library shows up as its own series with a poster
  and one episode. It has no provider IDs, and Seerr stays at PROCESSING.
- The real show imported by Sonarr into `/data/shows/<Title>` appears as a **second, separate series**.
  Jellyfin neither merges nor mixes their episodes. After the placeholder is deleted, one series remains.
- With 2 of 6 episodes imported, Seerr shows PARTIALLY_AVAILABLE and sends no MEDIA_AVAILABLE notice,
  which is correct.
- The spec fallback ("no placeholders for shows") is **not needed**.

## OQ3: targeted refresh

| Method | Time until visible | Full library scan in the log |
|---|---|---|
| `POST /Library/Media/Updated` with the new folder path | **60 s** (Jellyfin's `LibraryMonitorDelay`, default 60) | no: logs `"movies" ("/data/placeholders/movies") will be refreshed`, so only the parent folder |
| `POST /Items/{libraryId}/Refresh?Recursive=true` | < 1 s on the near-empty test library | no "Scan Media Library" task, but it walks the whole library |

- The physical folder (`/data/placeholders/movies`) is not exposed as an item through Jellyfin's HTTP
  API, so a folder-only refresh cannot be called from outside.
- **Decision:** the plugin refreshes **in-process**: `ILibraryManager.FindByPath(folder, isFolder: true)`,
  then validates only that folder's children. Phase 3 has to confirm this is fast. Fallback 1 is the
  path-based report (`ILibraryMonitor.ReportFileSystemChanged`, the same as `Media/Updated`), which
  is folder-only but delayed by `LibraryMonitorDelay`. Fallback 2 is a refresh of the affected library,
  as the spec allows.
- The real item after a Radarr import goes through the same path. A 60 s delay would directly delay the
  "ready to watch" alert, so the in-process folder refresh matters for that too.

## OQ5: the plugin can add the placeholder path itself

- `POST /Library/VirtualFolders/Paths` (`{"Name": "Movies", "PathInfo": {"Path": ...}}`,
  `refreshLibrary=false`) adds the path. In-process the plugin uses the matching `ILibraryManager` call.
- **Gotcha:** during a scan Jellyfin skips a library folder that is empty ("inaccessible or empty,
  skipping"), and a folder it skipped is unknown to later path-based refreshes. So the plugin writes a
  small marker file into the placeholder root **before** adding the path, and runs one refresh of that
  library right after (once, on the admin's click).

## OQ10: Seerr exposes the requester's Jellyfin user ID

`GET /api/v1/request` gives `requestedBy.jellyfinUserId`, equal to the Jellyfin user ID without
dashes, plus `jellyfinUsername`. The request also carries `rootFolder`, which helps the library mapping (OQ4), and
`media.externalServiceId` (the Radarr/Sonarr ID), `media.tmdbId`, `media.tvdbId` and `media.status`.

## Seerr status values seen

`media.status`: 2 PENDING, 3 PROCESSING (approved, not available), 4 PARTIALLY_AVAILABLE, 5 AVAILABLE.
`request.status`: 1 pending approval, 2 approved. Seerr also flips to AVAILABLE through its
`radarr-scan` job as soon as Radarr has the file, independent of Jellyfin.

## Still open from this area

- Play in a TV app (acceptance criterion): maintainer checkpoint. Play in Jellyfin Web runs in the e2e
  suite (Playwright, headless); here only the stream endpoint was checked.
- Whether the in-process folder refresh is fast and leaves the rest of the library alone: Phase 3.
