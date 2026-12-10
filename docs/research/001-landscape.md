# Research: download progress in Jellyfin (landscape, 2026-12-10)

Input for spec `001-jellyfin-download-progress`. Items marked *unverified* come from search
snippets or memory, not from a page that was read, and still need a check against the docs
or a live instance.

## What Jellyfin lets a plugin do

- **Server side (C# / .NET plugin):** full access. A plugin can add REST endpoints, scheduled
  tasks and config pages, and can listen to library events (item added). It can call
  external APIs server-side, so API keys never reach the browser.
- **Web client UI:** Jellyfin has no official API for injecting UI into jellyfin-web. The
  community standard is **File Transformation** (IAmParadox27). It lets plugins rewrite
  files served by jellyfin-web (for example, add a `<script>` to index.html) without touching
  disk. It is registered by reflection and is "strictly 1 version compatible", so it must be
  rebuilt for each Jellyfin release.
- **Plugin Pages** (IAmParadox27, depends on File Transformation) adds user-facing pages to
  the sidebar in native styling. Jellyfin Enhanced uses it for its Requests and Calendar
  pages. **Home Screen Sections** adds rows to the home screen.
- **Native clients** (Android TV, Swiftfin, Findroid, Roku, Kodi) cannot be modified by
  plugins. The official Android/iOS apps embed the web UI, so injected UI shows up there.
  On TV apps only server-side effects are visible (for example, a virtual item or a
  collection).
- **Notifications:** Jellyfin 10.9 removed built-in notifications. The **Webhook** plugin is
  the standard route (Discord, Gotify, ntfy, Telegram, generic HTTP). A plugin can also send
  "messages to session" (a toast in active clients, *unverified*) or call ntfy, Pushover and similar
  services itself.

## Existing projects

| Project | Type | What it covers | Gap vs. this project's idea |
|---|---|---|---|
| **Jellyfin Enhanced** (n00bcodr, GPL-3.0, ~2.1k stars, targets 10.11 + 12.x) | Jellyfin plugin, injected web UI + Plugin Pages | **Progress ring on the poster** (cards and detail page) for movies/series/seasons/episodes in a Sonarr/Radarr queue: "Downloading N%", spinning "Downloading", pulsing "Almost ready" (awaiting import). **Admin-only.** Detail page polls every 2-5 s. Manage dialog with time left and import states (Waiting for import, Importing, Import needs attention, Failed, Paused, Download client unavailable...). Requests page: Seerr requests + Downloads section (title, progress, size, ETA), approve/decline for managers, request from detail pages. Download bars in Seerr "More Info" for titles not yet in the library. **Native Poster Tags (experimental):** the server draws tags into the poster image it serves, so they show on Android TV, Tizen, Swiftfin, Findroid, Streamyfin. | Reads **only the arr queue**, not SABnzbd, so no repair/unpack stages. The poster ring is **admin-only**, and new films not yet in the library are "left to Jellyfin's library scan". No cover-art placeholder for not-yet-existing items in the library views. **No "ready to watch" notification.** No pause/resume. No end-to-end timeline. No other download clients. |
| **MonWUI** (G-grbz) | Jellyfin plugin, injected UI | Seerr/arr request layer, admin approval, notification panel, download % from arr queue | Same arr-queue-only limit |
| **JellyDash** (themartz90, MIT) | Separate Docker app (PHP), not a plugin | Downloads page that reads SABnzbd, NZBGet, qBittorrent, Transmission and Deluge directly (read-only), plus Seerr requests and notifications | Not inside Jellyfin |
| **Seerr** (merger of Overseerr + Jellyseerr, 2025/26) | Separate app | Requests, approval, availability notifications, basic download status from arr | Not inside Jellyfin |
| **Radarr/Sonarr "Connect: Emby / Jellyfin"** | Built into arr | Notifies Jellyfin and refreshes the library on import (*unverified for current Jellyfin: whether it is a targeted or full scan*) | Existence and behaviour *unverified*; if present, it partly solves "sync the right library" |

## External APIs (relevant fields)

- **SABnzbd** (`/api?mode=...&apikey=...&output=json`, current 5.1):
  - `mode=queue` slots: `nzo_id`, `filename`, `cat`, `status` (Downloading/Queued/Paused/
    Propagating/Fetching), `percentage`, `timeleft`, `mb`, `mbleft`. Can be filtered by
    `nzo_ids=`.
  - `mode=history` slots carry the post-processing states: Queued, QuickCheck, Verifying,
    Repairing, **Extracting**, Moving, Running, Completed, Failed; plus `fail_message` and
    `stage_log`.
  - The full API key is needed for reading. The NZB key only allows adding jobs.
- **Radarr/Sonarr v3** `/api/v3/queue` (*field list unverified*): `downloadId`, `downloadClient`, `status`,
  `trackedDownloadState` (downloading / importPending / importing / imported /
  failedPending / failed …), `trackedDownloadStatus`, `sizeleft`, `timeleft`,
  `movieId`/`seriesId`/`episodeId`. `downloadId` *very likely* equals SABnzbd's `nzo_id`
  (*unverified*). Movie/series records carry TMDB/TVDB/IMDb IDs, which can be matched to
  Jellyfin items via provider IDs.
- **Seerr** API (*unverified*): requests with status (pending/approved/declined), media status
  (processing/partially available/available), TMDB IDs, approve/decline endpoints.

## Takeaways for the spec

1. Much of the idea already exists in Jellyfin Enhanced: a Requests page with progress
   bars, and a progress ring on posters and the detail page (admin-only, arr queue only).
   The remaining new value is: **(a)** real download-client stages (verifying, repairing,
   unpacking, moving) from SABnzbd directly, **(b)** progress visible to normal users for
   their own requests, **(c)** films not yet in the library (placeholder with cover art;
   feasibility *unresearched*), **(d)** an end-to-end timeline (requested → approved →
   grabbed → downloading → unpacking → importing → in Jellyfin → playable), **(e)** a
   targeted library refresh and a "ready to watch" notification once Jellyfin has really
   indexed the item, and **(f)** visibility on TV apps via server-drawn poster overlays
   (the technique JE's Native Poster Tags proves).
2. The decision between building our own plugin and contributing to Jellyfin Enhanced
   comes first.
3. Visibility on TV apps: injected UI works only in the web UI, Jellyfin Desktop and the
   official mobile apps (which embed the web UI). TV apps can only show what the server
   serves: overlays drawn into poster images (proven by JE), or items and collections.
4. Security: keep API keys server-side only, enforce per-user visibility (only your own
   requests, or admins only), never proxy arbitrary URLs (SSRF), and have the injected JS
   render without innerHTML on external strings (release names are attacker-controlled
   input).

## Sources

- https://github.com/n00bcodr/Jellyfin-Enhanced
- https://github.com/G-grbz/Jellyfin-MonWUI-Plugin (docs/seerr-arr-integration.md)
- https://github.com/themartz90/jellydash
- https://github.com/IAmParadox27/jellyfin-plugin-file-transformation
- https://github.com/IAmParadox27/jellyfin-plugin-pages
- https://sabnzbd.org/wiki/configuration/5.1/api
- https://github.com/TheIndieArmy/placeholdarr
- https://github.com/SeaweedbrainCY/jellyfin-newsletter/issues/178
- https://wiki.servarr.com/radarr/troubleshooting (snippet: ~1 min refresh)
- https://forums.sonarr.tv/t/reducing-time-to-pick-up-downloads-from-client/28036
- https://developer.apple.com/documentation/usernotifications/sending-web-push-notifications-in-web-apps-and-browsers
- https://webkit.org/blog/13878/web-push-for-web-apps-on-ios-and-ipados/
- https://developer.apple.com/forums/thread/728537 (WKWebView: no web push)
- https://documentation.onesignal.com/docs/web-push-for-ios (iOS 26 default web-app mode)
- App Store listings: Jellyfin Mobile, JellyTV, Moonfin, Streamyfin
- https://n00bcodr.github.io/Jellyfin-Enhanced/latest/arr/arr-features/
- https://n00bcodr.github.io/Jellyfin-Enhanced/latest/seerr/seerr-features/
- https://n00bcodr.github.io/Jellyfin-Enhanced/latest/enhanced/tags-server/
- Search snippets only, not read: wiki.servarr.com/Radarr_Activity, docs.seerr.dev/blog/seerr-release,
  jellyfin.org/posts/jellyfin-release-10.9.0, Jellyfin forum threads on the 10.9 webhook change

## Decisions from the maintainer (interview round 1, 2026-12-10)

- **Own plugin**, no dependency on Jellyfin Enhanced (JE) and no contributions to it. The
  plugin detects whether JE is installed with its download-progress feature turned on. If
  so, it tells the admin to turn that feature off in JE and says exactly where the setting is.
- **Audience: everyone sees all progress.** A user sees their own requests first. Other
  people's requests are on a separate tab (or similar), each with its current stage.
  Requests can come from JE's Seerr integration in Jellyfin Web or from other apps (Moonfin,
  spelling unconfirmed). The progress shows in Jellyfin either way, so the source of truth is
  Seerr / the arr stack, not the client that made the request.
- **Security:** the API keys for Radarr, Sonarr, SABnzbd and Seerr stay on the server and
  are never visible to a user: not in the browser, not in network responses, not in logs.
- **Clients:** web and phone apps first. TV apps are wanted in a later version.
- **Look:** the reference setup uses **KefinTweaks** with several themes. The new UI must follow the
  active theme (Jellyfin/theme CSS variables and classes) and not look out of place next to
  other plugins.
- **Testing:** manual testing happens on the reference setup, with the maintainer's
  permission for each step that restarts Jellyfin or needs credentials.
- **Mockup pick (round 2):** **B, the Downloads page in the sidebar, is the base of v1.**
  Plus A's **poster bar**, without A's detail-page panel. Wish: a requested film (example:
  a well-known film) appears in the main library right away as a **placeholder**
  with the progress bar on its poster, if that is feasible.
- **Speed is critical:** measure the delay from Radarr/Sonarr/SABnzbd to the view, and design
  for a short one.
- **New: action buttons on a download**, for example Radarr's "remove from queue + blocklist
  release + search again". Reason: a release that would take two hours gets replaced by one
  that takes two minutes.
- Not yet decided: C (chain timeline, approve/decline), D (home row, ready alert), and who
  may press action buttons.

## Research round 2

### Placeholders for films not in Jellyfin yet

- Radarr's "create empty movie folders" does **not** make a title visible: Jellyfin hides
  folders without a video file (jellyfin-newsletter issue #178).
- **Placeholdarr** (TheIndieArmy, AI-developed per its README) creates lightweight
  placeholder files in placeholder libraries so that titles show in Jellyfin/Plex/Emby. This
  proves the file-based approach. A WIP plugin (AIRecommendations) uses a tiny real .mp4
  instead of a .strm.
- Options for us:
  1. **Placeholder file in a plugin-owned folder** that is added once as an extra path of
     the Movies library. Jellyfin indexes it as a normal movie (TMDB match via a
     `[tmdbid-…]` name or an NFO), so it shows in **all** clients, TV included. The poster
     bar is injected on top (web) or drawn into the image (TV, later). When Radarr imports
     the real file, the plugin deletes the placeholder and triggers a scan of that folder.
     Costs: one-time library setup, write access to a folder, a short moment where both
     exist, and playing the placeholder must show a "not ready yet" clip or message.
  2. **Fake cards injected into the web library grid only.** No files, but web only, and
     fragile with sorting, filters and paging.
  3. **No placeholders in v1.** The poster bar only on items that already exist (new
     episodes, quality upgrades); new films appear only on the Downloads page.
- Feasibility of a plugin creating **virtual DB items** without a file: *unresearched,
  likely removed by library scans*; not offered.

### Latency

- Radarr/Sonarr refresh their queue from the download client roughly **once a minute**
  ("Refresh Monitored Downloads"; Sonarr forum: not configurable; *Radarr interval
  unverified*). Reading only the arr queue therefore lags by up to ~60 s.
- Fast path: poll **SABnzbd directly** (cheap API, about every 1–2 s while someone is
  viewing) and match by `downloadId` = `nzo_id`. Use **webhooks** from Seerr (request
  created/approved) and Radarr/Sonarr (On Grab, On Import, On Download Failure) for state
  changes, instead of waiting for the next poll. Push to the browser over a live connection
  or with short polling.
- Measuring the delay on the reference setup needs its API keys and Jellyfin: done during
  implementation and testing, with the maintainer's permission.

### Action buttons

- Radarr/Sonarr can remove a queue item with blocklist and trigger a new search in one call
  (`DELETE /api/v3/queue/{id}?removeFromClient=true&blocklist=true&skipRedownload=false`,
  *parameter names unverified*). Further candidates: SABnzbd pause/resume, priority, or
  "search again" without blocklisting.

## Decisions from the maintainer (rounds 3–4, 2026-12-10)

- **Placeholders:** use placeholder files in a plugin-owned folder, added as an extra path of
  the Movies library (option 1 above).
- **Action buttons** (blocklist + search again, and so on): **admins only**.
- **Extras in v1:** ready alert (D), chain steps on each card (C), approve/decline of Seerr
  requests for admins (C), and the "On its way" home row (D). So everything from C and D
  except the separate timeline layout.
- **Series:** one card per season ("4 of 10 episodes ready" plus the bar of the current
  episode, expandable to the episode list). New shows get a placeholder like films.
- **Ready alert:** a toast in Jellyfin plus a phone push, **only to the requester**.
- **Instances:** one Radarr and one Sonarr; **several download clients**. Direct connection
  in v1: **SABnzbd and qBittorrent**; other clients through the arr queue.
- Pending: what Play on a placeholder does.

## Decisions from the maintainer (round 5, 2026-12-10), these override earlier form answers

- **Placeholder conditions:** Radarr/Sonarr must never have to overwrite the dummy file. The
  plugin removes it itself after the import. No leftovers: a cleanup check catches orphaned
  placeholders, and there is a test for exactly that. A short delay before a placeholder
  appears (library scan) is fine. After an import, **do not rescan everything**: refresh only
  the library, ideally only the folder, where the item was added.
- **Several root folders / libraries:** movies, anime movies, series, anime series (the maintainer is
  unsure whether these are root folders or profiles). A placeholder lands in the matching
  Jellyfin library, and only that library is refreshed. Expected to come up in testing.
- **Series cards:** if Sonarr grabs a whole season as one download, show it as one download.
  **Never show "missing"**: only items that are requested, downloading or further along. With
  several episodes, show a count ("6 of 10 episodes done") and **at most two states per card**
  (for example "done" on top, "downloading" below). The state most episodes are in comes first.
- **Ready alert receivers:** by default **the requester and all admins**. Who gets notified is
  a plugin setting.
- **Download clients:** v1 connects directly to SABnzbd and qBittorrent. Version 2 adds NZBGet
  and other clients, clearly marked as untested.
- **Name:** `jellyfin-download-progress` is a working name; the maintainer will pick the final name later.
- **Push:** nothing extra to install or host. The maintainer wants the push to come from the Jellyfin app
  on the iPhone and from the browser's built-in notifications. External services only as an
  optional setting for other users of the plugin.

## Research round 3: push without extra installs

- **Official Jellyfin apps (Jellyfin Mobile iOS/Android):** no push-notification feature found
  in their listings. Jellyfin has no push infrastructure (APNs/FCM) a plugin could use, so
  **a server plugin cannot make the official app show a push while it is closed.** While the
  app is open, it shows the injected web UI, so an in-app toast works there. Third-party
  clients do have their own push (JellyTV advertises "push notifications for new content"
  with a companion plugin; Streamyfin sends some notifications). **Moonfin** exists (iOS app
  plus a Moonfin plugin for settings sync), which confirms the app name mentioned in the interview.
- **Web push inside app webviews:** Apple DTS: "Web Push Notifications will not work in apps
  with a WKWebView". So no web push from inside Jellyfin Mobile on iOS. Android WebView: *not
  confirmed by sources; believed unsupported*.
- **Browser, page open (tab may be in the background):** the Notification API shows system
  notifications with no push service. It needs permission given after a click, and a secure
  context (HTTPS or localhost).
- **Browser, page closed: real Web Push** (service worker + Push API + VAPID keys on the
  server). Delivery goes through the browser vendor's push service (Google, Mozilla, Apple):
  free and nothing to install, but the Jellyfin server needs outbound internet access and
  Jellyfin must be served over HTTPS. Desktop Chrome, Firefox, Edge and Safari support it.
- **iPhone/iPad:** Web Push works **only for Home Screen web apps** (iOS 16.4+), not in Safari
  tabs and not inside the Jellyfin app. Permission must follow a tap. Every push must show a
  visible notification, otherwise Safari revokes the permission. On iOS 26, sites added to the
  Home Screen open as web apps by default. Jellyfin Web ships a web app manifest, so "Add to
  Home Screen" with Jellyfin's own URL is the closest no-install path.
- *Unverified, to check during implementation:* whether a plugin can register its own service
  worker next to jellyfin-web's (a separate scope under the plugin's path should work for
  push), and whether the Jellyfin URL used on the phone is HTTPS.
- Server-to-session messages (the "broadcast a message to connected users" that Jellyfin
  Enhanced uses) can show a toast or dialog in open clients; *exact API unverified*.

## Decisions from the maintainer (rounds 6–7, 2026-12-10)

- **Push:** web push to browsers and to the iPhone Home Screen web app, plus a message inside
  Jellyfin while it is open (the Jellyfin app included). ntfy or a webhook is only an
  optional setting for other users of the plugin.
- **Play on a placeholder:** a short "not ready yet" clip, the same in every app.
- **Placeholder timing:** it appears only **after approval**, when Radarr/Sonarr has the
  title. Pending requests appear on the Downloads page only.
- **Failures:** the card stays and shows "needs attention" with the reason, for everyone.
  Admins get alerted and can use the action buttons. The placeholder stays until the problem
  is resolved or the request is removed.
- **Ready list:** finished items stay on the Downloads page for **24 hours**.
- **Speed targets:** progress from SABnzbd/qBittorrent appears on screen within **2 s**, step
  changes via webhooks within **5 s**, and other clients via the arr queue within ~60 s.
- **Others tab:** requester names are **hidden** from normal users; admins see them.

## Decisions from the maintainer (round 8, 2026-12-10)

- **Placeholder timing (overrides round 6):** a title that is approved **and released**
  gets its placeholder **right on approval**, not only once a download starts. A title that
  is **not released yet** gets **no placeholder**. It shows on the Downloads page in its own
  tab, "Waiting for release".
- **New: mark as "waiting for release" by hand.** When a title is out but no release can be
  found, it can be marked "not released yet" on the Downloads page with a retry choice
  ("try again in 20 days / 1 month / 2 months"). *Assumption:* admins only, following the
  admin-only rule for action buttons.
- **External webhook for the admin** (for example Discord on a phone, enabled later): admin alerts,
  including failed and stuck downloads. Its **security is a requirement**: who may set it,
  where the URL is stored, what a message may and must never contain, which targets are
  allowed. The spec must name the risks and how the design handles them.
- **Unpacking estimate:** show an estimated unpack time, if an honest one is possible, labelled
  as an estimate.
- **Why (for the Summary):** today, after a request, the admin has to open Radarr (log in again,
  slow) to see it is there, then SABnzbd to see whether and how far it is downloading. The
  maintainer wants all of that in Jellyfin.
- **Downloads without a Seerr request** (added in Radarr/Sonarr directly, upgrades, automatic
  episode grabs): **treat them like requests**: a card on the Downloads page and a placeholder
  in the library. Fallback, if the performance cost is too high or the download is very short:
  Downloads page only, no placeholder.
- **Performance answer given to the maintainer:** new downloads are detected by Radarr/Sonarr's "On
  Grab" webhook, so nothing polls the arr apps all the time. Polling of SABnzbd and
  qBittorrent happens only while downloads are active: fast while someone has a view open,
  slow otherwise. Each poll is one small local HTTP call, so the cost is negligible. The real
  cost of a placeholder is one tiny file plus a refresh of one folder. **Short downloads:**
  the placeholder is created only when the download is still running after a grace period, or
  its time left exceeds it. Titles that already exist in Jellyfin (upgrades, new episodes of a
  show in the library) get no placeholder, only the bar on the existing poster.

## Research round 4: unpacking estimate

- SABnzbd queue slots carry a `direct_unpack` counter (example "10/30"): with Direct Unpack
  on, archives are unpacked **during** the download, which is why unpacking is sometimes
  instant afterwards.
- After the download, the job moves to history with status Verifying/Repairing/Extracting/
  Moving. `stage_log` holds per-stage results; *whether it holds durations, and what
  `action_line` shows live during extraction, is unverified*.
- **Honest estimate:** learn this server's unpack rate (seconds per GB, separately for
  "direct unpack already done" vs "full unpack" and "repair needed") from past jobs the
  plugin observed itself (timestamps of status changes). The estimate is that rate × size,
  shown as "about N min (estimate)". With too few observations, show no number, only
  "Unpacking". A repair (par2) makes any estimate unreliable, so show "repairing" without a
  time.
- Sources (snippets only): sabnzbd.org/wiki/configuration/4.5/api (queue example with
  `direct_unpack`); SABnzbd forum threads on direct-unpack counters in history.
- **Grace period for placeholders:** **30 seconds**: a placeholder is created only when the
  download is still running after 30 s (admin setting).
- **External webhook content:** title + state + the public TMDB poster URL. Never API keys,
  server addresses, links to the Jellyfin server, file paths, release names or user names.

## Corrections from the maintainer (after the spec draft, 2026-12-10)

- External webhook content: also the **requester's name** (the answer was "everything"). The
  name is a setting, on by default, that can be turned off. Never keys, addresses, server
  links, paths or release names.
- Grace period (default 30 s, changeable) applies **only to downloads without a request**.
  Approved, released requests get their placeholder right at approval.
- Confirmed: exactly one Radarr, one Sonarr, one SABnzbd and one qBittorrent.
- Confirmed later: admin alert per pending request; extra admin actions (pause, resume, remove, search again without blocklist).
