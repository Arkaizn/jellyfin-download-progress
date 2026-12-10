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

### In-process folder refresh, measured (plugin 0.1, 3,000 films)

Measured with `test/spike/refresh_scale_spike.py`: the Movies library held 3,000 dummy films (locked NFOs,
no internet lookups), and the plugin's scheduled task "Refresh download and placeholder folders" ran
`TargetedRefresh` (`ILibraryManager.FindByPath` + `Folder.ValidateChildren(recursive: false)` on the
nearest known folder, then a recursive validate of the new folder only).

| Case | Time | Note |
|---|---|---|
| Full library scan, for comparison | 229 s | Jellyfin's "Scan Media Library" |
| New placeholder in `/data/placeholders/movies` | **0.1 s** until visible (refresh 142 ms) | that folder only |
| New film folder in the 3,000-title `/data/movies` (like a Radarr import) | **1.0–2.5 s** until visible | non-recursive: lists the root, does not open the other 3,000 titles |
| Placeholder and imported film deleted | **1.7 s** until gone | the parent folder's validate removes them |
| Same with realtime monitoring on, after waiting 70 s | 1 item, no duplicate | the monitor's later refresh finds nothing new |

No "Scan Media Library" task ran in any of these cases. **OQ3 is closed:** the plugin refreshes the
affected folder in-process. A refresh of the whole library stays only as the fallback when no known
folder contains the path.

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

# Download stack findings (OQ7, OQ11, webhooks)

Probed with `test/spike/download_probe.py`, `blocklist_probe.py` and `capture_api.py` against the
fake indexer, fake NNTP server and seeder (`test/stack/fakes`). Additional versions: SABnzbd 5.1.3,
qBittorrent 5.3.1 (libtorrent 2.1.3). The captured API responses and webhook bodies are the unit-test
fixtures in `tests/Jellyfin.Plugin.DownloadProgress.Tests/Fixtures`.

## OQ7: download ID matching, confirmed

- **SABnzbd:** the Radarr/Sonarr queue `downloadId` equals SABnzbd's `nzo_id` exactly
  (for example `1abeb342-f650-44bd-af1b-4b925e479ac2`).
- **qBittorrent:** `downloadId` is the info hash in **upper case**, while qBittorrent reports it in lower
  case. Compare case-insensitively.
- **Remove + blocklist + search again (Radarr 7):**
  `DELETE /api/v3/queue/{queueId}?removeFromClient=true&blocklist=true&skipRedownload=false`. The job
  disappears from SABnzbd, the release lands in `/api/v3/blocklist`, and Radarr grabbed the other
  release by itself **8 s** later. Sonarr 4 has the same endpoint.
  "Search again" without blocklisting is a `MoviesSearch` command (`{"name":"MoviesSearch","movieIds":[id]}`)
  in Radarr, or `SeasonSearch`/`EpisodeSearch` in Sonarr.

## OQ11: unpack data in SABnzbd

- History slot `status` goes through `Verifying` → `Repairing` → (`Extracting`) → `Completed` or
  `Failed`. `action_line` carries live text such as `"Verifying: 04/09"` and `"Repairing: 100%"`.
- `stage_log` holds per-stage results with durations as text, for example
  `Unpack: "[…7z] Unpacked 1 files/folders in 0 seconds"` and
  `Download: "Downloaded in 1 min 3 seconds at an average of 1023 KB/s"`. The slot also has
  `download_time` and `postproc_time` in seconds.
- **Estimator input:** `postproc_time` and the plugin's own status-change timestamps are reliable.
  The `stage_log` text is a bonus but not parsed (its wording can change).
- `Failed` slots carry `fail_message`, for example `"Aborted, cannot be completed - https://sabnzbd.org/not-complete"`.
  The plugin must not pass this URL-bearing text to normal users; it maps to a plain reason.

## Latency between client and arr queue

- SABnzbd finished post-processing at 17 s, but Radarr's queue showed `completed/importPending` only
  at 55 s, about 40 s later (its refresh interval). A qBittorrent download was seen as done after about 14 s.
- The plugin therefore reads progress **and** post-processing states from SABnzbd/qBittorrent
  directly, and uses the arr queue only for matching and import states.

## Webhooks

- **Radarr 7 and Sonarr 4 have no "On Download Failure" webhook event.** The Webhook connection
  offers `onGrab`, `onDownload` (import), `onUpgrade`, `onImportComplete` (Sonarr), `onRename`,
  `onMovieAdded`/`onSeriesAdd`, `onMovieDelete`/`onSeriesDelete`, file deletes, health issue/restored,
  application update and `onManualInteractionRequired`. Failures are detected from the download
  client (SABnzbd history `Failed`, qBittorrent `error`/`missingFiles`) and Radarr's history
  (`eventType: downloadFailed`). The plugin keeps polling a client while it has active jobs, so a
  failure is seen within one poll interval.
- Seerr sends `MEDIA_PENDING`, `MEDIA_APPROVED`, `MEDIA_AUTO_APPROVED`, `MEDIA_AVAILABLE`,
  `MEDIA_DECLINED` and `MEDIA_FAILED` to its webhook agent (body template configurable; the default
  one includes `media.tmdbId`, `media.tvdbId` and `request.request_id`).
- Radarr payload `eventType` values seen: `MovieAdded`, `Grab`, `Download`. Sonarr: `Grab`, `Download`.

## States captured for the step mapping (`test/spike/states_probe.py`)

Captured from real runs (SABnzbd 5.1.3, qBittorrent 5.3.1, Radarr 7.0.3, Sonarr 4.0.20); the files that the
tests use are in `tests/.../Fixtures`.

| Situation | What the services report | Card |
|---|---|---|
| SABnzbd unpacking (80 MB PPMd archive) | history `Extracting`, action line `Unpacking: <name>`, about 25 s | Unpacking |
| SABnzbd job paused | queue slot `Paused`; Radarr queue `status: paused`, state `downloading` | Paused |
| qBittorrent stopped | `stoppedDL`; `/api/v2/torrents/pause` and `/resume` answer **404**, `stop`/`start` work | Paused |
| Torrent without peers | qBittorrent `stalledDL`; Radarr `status: warning`, error "The download is stalled with no connections" | Downloading, stalled |
| Download failed | SABnzbd history `Failed`; Radarr drops the queue entry within seconds, history `downloadFailed`, release blocklisted | Needs attention (kept in memory until a new download starts) |
| Sample refused | Radarr state **`importPending`** with status `warning` and message "Sample" (not `importBlocked`) | Needs attention: import |
| Matched by id only | Radarr `importBlocked`, "Manual Import required" (fake release with the wrong year) | Needs attention: import |
| Season pack | one Sonarr queue record per episode, all with the same `downloadId` | one download on the season card |

Webhook event types seen: Radarr `Grab`, `Download`, `ManualInteractionRequired`, `MovieAdded`, `MovieDelete`;
Sonarr `Grab`, `Download`, `SeriesAdd`; Seerr `MEDIA_PENDING`, `MEDIA_APPROVED`, `MEDIA_DECLINED`,
`MEDIA_AVAILABLE`. Radarr 7 and Sonarr 4 send **no failure webhook**: failures are found by the next read of the
queue and the client, which the plugin does at most 30 s apart while a download is active.

## Fake stack notes

- The fake indexer returns one "canary" release for empty RSS queries, because Radarr/Sonarr reject an
  indexer whose test search returns nothing. The canary matches no real title.
- qBittorrent 5 answers a successful login with HTTP 204 (not `Ok.`) and "add torrent" with JSON.
  The plugin's qBittorrent client must accept both forms.
