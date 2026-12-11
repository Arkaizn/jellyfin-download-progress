# 001 · Jellyfin download progress

Status: draft spec, interview finished 2026-12-10 · Working name only, final project name
open · Research and decision log: [`docs/research/001-landscape.md`](../research/001-landscape.md)
· Mockups: https://claude.ai/artifact/NVrJh3xXxcgdrVrS9zt2jc (v1 = variant B plus the poster
bar from A, plus chain steps and approve/decline from C, plus home row and ready alert from D)

## Summary

Today, after requesting a film, the admin has to open Radarr (log in again, slow) to see that it
arrived, then open SABnzbd to see whether it is downloading and how far it is. Nothing tells
them when the film can really be watched.

This project is an open-source **Jellyfin server plugin** that follows every download
through the whole chain, inside Jellyfin:

requested (Seerr) → approved → grabbed (Radarr/Sonarr) → downloading (SABnzbd/qBittorrent)
→ verifying/repairing → unpacking → importing → in Jellyfin → ready to watch.

It adds a **Downloads page** to the Jellyfin sidebar with cover art, progress bars and the
current step. It puts a **placeholder** of a requested film or show into the matching
Jellyfin library, with a **progress bar on its poster**. It adds an **"On its way" row** to
the home screen. When the real item has been imported and indexed, the plugin removes the
placeholder, refreshes only the affected folder and sends a **"ready to watch" alert**.
Admins can approve or decline Seerr requests and act on downloads (for example blocklist the
release and search again) without leaving Jellyfin. All API keys stay on the server.

Tested against SABnzbd, qBittorrent, Radarr, Sonarr, Seerr and Jellyfin Web with KefinTweaks
themes. It is built to be extended to other download clients later.

## Goals

1. Show where every download stands, with real progress and stage, within **2 seconds** of
   the download client knowing it (SABnzbd, qBittorrent), and step changes within
   **5 seconds**.
2. Make a requested, released title visible in the normal Jellyfin library right after
   approval, as a placeholder with a progress bar, and replace it cleanly with the real item.
3. Tell people when something can really be played: after Jellyfin has indexed it, not when
   the download ends.
4. Let admins handle requests and stuck downloads from Jellyfin, without opening Seerr,
   Radarr, Sonarr or SABnzbd.
5. Never expose Radarr, Sonarr, SABnzbd, qBittorrent or Seerr credentials to any browser,
   network response or log.
6. Look native in Jellyfin Web under any active theme (KefinTweaks themes included) and next
   to other plugins.
7. Be fit for publishing as an open-source GitHub project: clear setup, documented security
   model, no dependency on Jellyfin Enhanced.

## Behaviour

### Who sees what

- **Every signed-in Jellyfin user** sees download progress on the poster bars and the "On its
  way" home row for every title **in the libraries their account can open**. For normal users
  these show **no requester names**.
- **Library access** *(added by the maintainer on 2026-12-11)*: a normal user sees only titles of
  libraries their Jellyfin account has access to, everywhere: home row, poster bars, the
  Downloads page and its count, and alerts. The server leaves the other titles out of its
  responses entirely; it does not only hide them in the page. Titles Jellyfin already has (the
  real item, a placeholder, or the copy an upgrade replaces) follow Jellyfin's own access check;
  titles not in Jellyfin yet follow the library the library mapping sends them to. A title with
  no mapped library is shown only to users with access to all libraries. This also applies to a
  user's own requests. Admins see everything.
- The **Downloads page** is per user: a normal user sees only **their own requests** there.
  Admins see everything, with three views: **"All"** (the default, their own requests first),
  **"Mine"** (their own requests) and **"Others"** (everyone else's requests, and all downloads
  without a Seerr request), with requester names. *(Changed by the maintainer on 2026-12-11:
  earlier, every user had the Mine / Others views; "All" was added the same day.)*
- Alerts go only to the requester and admins (see Notifications), and to a requester only for
  titles in libraries they can open.
- "Own" is decided by the requesting user in Seerr, matched to the Jellyfin user. Requests
  can come from any Seerr frontend (Jellyfin Enhanced's Seerr integration, Moonfin, the Seerr
  web UI and so on); the source app does not matter.
- **Action buttons, approve/decline and "mark as waiting for release" are admin-only.** The
  server enforces this, not only the UI. *(Mark as waiting being admin-only is an assumption,
  following the admin-only rule for actions.)*
- Normal users never receive release names, file paths, indexer or download-client details.
  They see title, year, cover, step, progress, size and time left.

### Downloads page

- A **"Downloads"** entry in the Jellyfin sidebar, with a count of active items (for normal users:
  their own active requests).
- Status tabs, as in the mockup plus the maintainer's addition: **Active** (grabbed up to importing,
  including "needs attention") · **Requested** (pending approval, or approved and searching; shown in
  groups: "Needs approval", "Searching", then "Not searching", see below) · **Not found** (released and searched for a
  long time without a release, see below) · **Waiting** (not released yet, a retry date, or on hold) ·
  **Ready**. For admins, the All / Mine / Others switch applies to every tab.
- Season cards and their episode lists show when unaired episodes air ("airs 18 Dec", "next episode
  18 Dec"), or that no air date is announced.
- **"Released"** means Radarr considers the film available (its minimum-availability rule),
  or, for shows, that the requested episodes have aired according to Sonarr. In a partly
  aired season, aired episodes count as normal, and unaired ones count as "waiting for
  release" on the season card. *(Default, see Open questions.)*
- One **card** per film, and per **season** for shows. A card shows: cover art, title (and
  season), the current **chain step** (requested, approved, grabbed, downloading,
  verifying/repairing, unpacking, importing, ready), a progress bar, size done/total, and time
  left.
- **Unpacking estimate:** while unpacking, the card shows "about N min (estimate)" when the
  plugin has enough past jobs on this server to estimate honestly. Otherwise it shows only
  "Unpacking". During repair it shows no time. It is always labelled as an estimate.
- **Seasons:** a card shows a count ("6 of 10 episodes done") and **at most two states at
  once**, the state most episodes are in first (for example "6 done" above "1 downloading").
  It can be expanded to the episode list. If Sonarr grabs a whole season as one download, it
  shows as one download. **Nothing is ever shown as "missing"**: only episodes that are
  requested, waiting, downloading or further along.
- **Ready:** finished items stay on the Ready tab for **24 hours**, with a Play button that
  opens the real Jellyfin item.
- **Failures and stuck items** (download failed, import needs attention, client unreachable): the
  card stays and shows **"Needs attention"** with a plain-language
  reason, for everyone. Admins are alerted (see Notifications) and see the action buttons.
- **Admin actions on a card** (as the target app supports them):
  - Blocklist this release and search for another one (Radarr/Sonarr).
  - Search again, without blocklisting.
  - Pause or resume the download (download client).
  - Remove the download.
  - Mark as **"waiting"**, with a retry choice: search again in 20 days, 1 month or 3 months,
    or **put on hold** (no automatic search). The card moves to the Waiting tab, its placeholder
    is removed, and the plugin asks Radarr/Sonarr to search again at that time. "Search now" on a
    waiting or held card searches and brings it back to Requested; a release that turns up anyway
    also brings it back.
  - The card shows its most likely action as a button; the others are under a "…" menu.
  - **Per tab** (a "…" next to the tabs): "Search again for all" on Requested and Waiting, and
    "Approve all" for pending requests. The server picks the cards; no other action runs in bulk.
  - Approve or decline a pending Seerr request.
  - Every action asks for confirmation and shows the result (done or failed, with reason).
- **Not found tab** (added 2026-12-11): an approved, released title that Radarr/Sonarr monitors
  and searches for, with no download, moves here once it has been searched for **30 days**
  (a setting, 1–365). The time counts from the later of the day Radarr/Sonarr added the title
  and the day it came out (film: digital or physical release, else in cinemas; season: the
  first aired episode without a file); without an added date, from when the plugin first saw
  it searching. Before that it stays on Requested under "Searching", without "Needs attention"
  and without an alert. A Not found card has no placeholder, no poster bar, is not on the home
  row and sends no push alert; it shows "searching for N days". Admin actions:
  - **Search again**, and "Search again for all" in the tab's "…" menu.
  - **Keep waiting** 3 months, 6 months or 1 year: the card moves to Waiting with that retry date.
  - **Remove request** (with confirmation): Radarr stops monitoring the film, or Sonarr the
    season (the rest of the series stays as it is), and the Seerr request is deleted. **No
    files are deleted.** A film can be requested again afterwards. A season with some episodes
    already in Jellyfin stays "partly available" in Seerr, which then refuses a new request for
    it ("No seasons available to request") until its media entry is cleared in Seerr (open
    question 15). A Seerr request that also covers
    other seasons that are not finished is kept; only the season is unmonitored, and the result
    says so. A card without a Seerr request offers **Stop searching** (unmonitor only).
- **Not searching** (added 2026-12-11, version 0.2.1): an approved title that Radarr/Sonarr does not
  have, or does not monitor, is shown in its own group at the end of Requested ("Not searching: not in
  Radarr/Sonarr" or "not monitored"), ten minutes after the plugin first saw it. It is searched for by
  nothing, so there is no "Search again". Instead:
  - **Remove request** (admins, with confirmation): only the Seerr request is deleted, and the card
    goes. Radarr/Sonarr and files stay as they are. A Seerr request that also covers other seasons
    that are not finished is kept, and the result says so.
  - **Open in Jellyfin** (everyone who sees the card): when the film or series is already in
    Jellyfin (a real item, never a placeholder), a link to its page.
  - The "On its way" home row leaves these titles out, unless the setting **Show "Not searching"
    titles in the "On its way" home row** is on (default: off, as they are not on their way).
- **Waiting for release tab:** approved titles that are **not released yet**, plus titles
  marked "waiting for release" by an admin. These show the expected release date (when known)
  or the next retry date.

### Placeholders in the library

- When a request is **approved and the title is released**, the plugin creates a placeholder
  **right at approval, with no grace period**, in the **Jellyfin library that matches** the Radarr/Sonarr root folder of the
  title (for example movies, anime movies, series, anime series). It does not wait for the
  download to start.
- **Not released yet:** no placeholder; the title is only on the Waiting for release tab.
  When it gets released and is approved, the placeholder follows.
- **Downloads without a Seerr request** (added directly in Radarr/Sonarr, automatic grabs) are
  treated like requests: a card and a placeholder. **Only for these**, the placeholder is
  created when the download is still running after a **grace period** (default **30 seconds**,
  changeable in the settings), so short downloads don't flash placeholders. The grace period
  never applies to approved requests.
- **Titles that already exist in Jellyfin** (quality upgrades, new episodes of a show that is
  already in the library) get **no placeholder**. The progress bar appears on the existing
  poster, and the new episode count on the season card.
- A placeholder looks like a normal film or show (real title, year, cover and metadata via
  TMDB/TVDB IDs). In Jellyfin Web and the phone apps, its poster carries the progress bar and
  step. **In v1, TV apps show the placeholder as a normal title without a bar.**
- **Pressing Play on a placeholder** plays a short "Not ready yet, still downloading" clip in
  every app.
- **Swap to the real item:** after Radarr/Sonarr has imported the real file, the plugin
  deletes the placeholder itself, then refreshes **only the affected folder** (falling back to
  only the affected library), never a full library scan. Radarr/Sonarr never have to overwrite
  or delete a placeholder file: placeholders live in a plugin-owned folder, never inside
  Radarr/Sonarr's root folders.
- **No leftovers:** a cleanup check (scheduled task, and at plugin start) removes every
  placeholder whose title has been imported, declined, removed from Radarr/Sonarr, or moved
  to Waiting for release. It also catches placeholders the plugin lost track of (for example
  after a crash). **It only ever deletes files it can recognise as its own placeholders**
  (plugin-specific marker), never anything else, even if the placeholder folder is pointed at
  a real media path by mistake.
- A short delay before a placeholder appears (the folder scan) is accepted.
- Placeholders also appear wherever Jellyfin lists titles ("Latest", search, collections,
  other plugins). Anything that reacts to "item added" (the Jellyfin Webhook plugin,
  newsletters, and possibly Seerr's Jellyfin sync, see Open question 1) may announce a
  placeholder as new. Users must be able to tell they are not playable yet (poster bar in web
  and phone apps; "not ready" clip everywhere).

### Poster progress bar

- On every poster (library grids, home rows, search results) of a placeholder or of an
  existing title with an active download: a thin progress bar plus a short step label, in
  Jellyfin Web, Jellyfin Desktop and the official phone apps (they embed Jellyfin Web).
- No separate detail-page panel (variant A's detail panel is not wanted). Clicking a
  placeholder opens its normal Jellyfin page; the bar is shown on its poster there too.

### Home screen row

- An **"On its way"** row on the Jellyfin home screen, with the user's own active titles first,
  then the others, without Not found titles and, by default, without "Not searching" ones (a
  setting). The posters carry progress bars and step labels. Clicking one opens the
  Downloads page at that card; for a normal user, someone else's title opens its Jellyfin item
  instead (the placeholder or the real item), since their Downloads page lists only their own.

### Notifications

- A **"ready to watch"** alert fires when the real item is **indexed and playable** in
  Jellyfin, not when the download ends. It names the title and opens the real Jellyfin item.
- **Receivers by default:** the requester **and all admins**. Admins can change this in the
  plugin settings (for example requester only).
- **Admins** also get alerts for "needs attention" (failed, stuck, import problem) and for new
  requests pending approval.
- **Channels, nothing extra to install:**
  - **In-app message** in every open Jellyfin Web, Desktop and phone-app session.
  - **Web push** to browsers and to Jellyfin added to the iPhone Home Screen (iOS 16.4+),
    also when Jellyfin is closed. A user opts in with a button in their settings (browsers
    require the permission prompt to follow a tap). This needs Jellyfin on HTTPS and outbound
    internet from the server; if either is missing, the settings say so and only in-app
    messages are used.
  - The **official Jellyfin iPhone app cannot get a push while closed**. Jellyfin has no push
    channel a plugin can use. This limitation is documented for users.
- **External webhook (admin-set)**, for example Discord on the admin's phone: sends admin alerts
  (ready, needs attention, pending approval). See Security for its rules. Further optional
  targets for other plugin users (ntfy, generic webhook) use the same rules.

### Speed

- While at least one user has a progress view open (Downloads page, a page with poster bars,
  or the home row), progress from **SABnzbd and qBittorrent** reaches the screen within
  **2 seconds**.
- **Step changes** (request created or approved, grabbed, imported, failed) reach the screen
  within **5 seconds**, via webhooks from Seerr, Radarr and Sonarr, not by waiting for a poll.
- Downloads in other clients are followed through the Radarr/Sonarr queue, which refreshes
  about once a minute. Their cards show "updates about every minute".
- When nobody is watching, the plugin polls download clients only while downloads are active,
  and slowly. It never polls Radarr/Sonarr continuously.
- The delay from client to screen is **measured** on the reference setup during testing, and the
  result is recorded.

### Jellyfin Enhanced coexistence

- The plugin does not depend on Jellyfin Enhanced (JE) and works without it.
- If JE is installed with its download-progress features on (the poster download ring and the
  Downloads section of its Requests page), the plugin's admin settings show a notice. It says
  that the features overlap, which setting to turn off in JE, and exactly where it is.
  Requests made through JE's Seerr integration keep working and are shown normally.

### Look

- All UI uses Jellyfin Web's own styles and the active theme's colors and fonts (Jellyfin and
  KefinTweaks theme variables and classes), so it follows theme switches and does not clash
  with other plugins. No hard-coded colors except for step colors, which come from the theme
  where possible.
- Cover art comes through Jellyfin or as public TMDB images. The browser never talks to
  Radarr, Sonarr, Seerr or a download client directly.

### Admin settings

- Plugin configuration page (admin only):
  - Connections: Seerr, Radarr, Sonarr, SABnzbd, qBittorrent (URL + API key or credentials),
    each with a "Test connection" button.
  - Mapping of Radarr/Sonarr root folders to Jellyfin libraries, with a one-click "add
    placeholder folder to this library". Nothing in Jellyfin's library setup changes without
    that click.
  - Grace period for downloads without a request (default 30 s, changeable), Ready retention (default 24 h), notification receivers
    (default requester + admins), webhook targets.
  - Webhook URLs and an inbound secret for Seerr/Radarr/Sonarr to call the plugin, with copy
    buttons and short setup instructions for each app.
  - The JE coexistence notice.
- Download clients other than SABnzbd and qBittorrent are not offered in v1; v2 adds NZBGet
  and others, marked **untested**.

## Security

The maintainer is careful with everything that leaves the setup; these are requirements, not hints.

- **Secrets stay server-side.** API keys and passwords for Seerr, Radarr, Sonarr, SABnzbd and
  qBittorrent are stored only on the server. They are **write-only** in the settings: after
  saving, the page shows "set" and never sends the value back, not even to admins. They never
  appear in any API response, the injected scripts, the HTML or the browser's network traffic.
- **No secrets in logs.** SABnzbd takes its key in the URL query, so request URLs to external
  services are never logged in full. Errors are logged without URLs, headers or bodies that may
  carry credentials.
- **No open proxy.** The browser can only call the plugin's own fixed endpoints. The plugin
  calls only the service URLs an admin configured. No endpoint takes a URL, host or path from
  the browser (no SSRF).
- **Authorization on the server.** Every plugin endpoint requires a signed-in Jellyfin user.
  Admin-only actions are checked on the server. Hidden requester names and hidden release
  details are removed on the server before sending, not just hidden in the UI.
- **Inbound webhooks** from Seerr, Radarr and Sonarr are authenticated with a shared secret
  generated by the plugin. Unauthenticated or malformed calls are rejected with no effect.
  Authenticated calls never change state from their content alone; they only trigger a
  re-check of the real state via the APIs. The inbound secret is the one secret shown in the
  settings, to an admin, so it can be copied into Seerr/Radarr/Sonarr, and it can be
  regenerated.
- **Safe rendering.** Titles, release names and messages from external services are treated
  as untrusted text and are never rendered as HTML.
- **Outbound webhook (Discord and similar):**
  - Only admins can set or change a target. The URL is a secret (it carries Discord's token):
    stored server-side, write-only, never logged, never shown again after saving.
  - Allowed targets: HTTPS URLs only. Discord targets must match Discord's webhook URL shape.
    Generic targets need an explicit admin confirmation that names the host. Redirects are not
    followed.
  - Message content: title, year, state ("ready", "needs attention: import failed", "waiting
    for approval"), the **public TMDB poster URL** and the **requester's name**. The name is a
    setting, **on by default**, that the admin can turn off. **Never:** API keys, server or
    service addresses, links to the Jellyfin server, file paths, release names or indexer
    names.
  - Risks and how the design handles them:
    - A leaked URL lets others post into the channel: the URL is treated as a secret and can
      be replaced at any time.
    - Data leaves the setup: messages carry only the fields above.
    - **The requester's name leaves the setup.** It is stored on Discord's (or the target's)
      servers, together with what that person requested, and anyone in the channel can read
      it. This is a personal data point about another user of the server. The maintainer accepts it by
      default, and the setting turns it off; the settings page states this risk next to the
      switch.
    - SSRF or exfiltration through a crafted URL: admin-only, HTTPS-only, allow-listed shape,
      no redirects.
    - Discord down or rate-limiting: retried a few times, then dropped and logged without the
      URL. It never blocks the plugin.
- **Web push:** the VAPID private key is generated and kept on the server. Push payloads carry
  only title, state and a link to the Jellyfin item.
- The repository documents this model in a SECURITY.md, including how to report issues.

## Data & interfaces

- **Jellyfin plugin** (server, .NET) for the current stable Jellyfin (10.11.x at the time of
  writing; target version confirmed in planning). Rebuilt per Jellyfin release.
- **Web UI injection:** a sidebar page, poster overlays and a home row in Jellyfin Web, using
  the community plugins **File Transformation** and **Plugin Pages** (and **Home Screen
  Sections** if needed for the row), declared as prerequisites. Alternatives to these are a
  planning decision.
- **Tracked item** (the plugin's own record per film or season): source (Seerr request or
  arr-only), Seerr request ID and requester, TMDB/TVDB/IMDb IDs, Radarr movie or Sonarr
  series/season/episodes, root folder → Jellyfin library, release status, download client
  and download ID, current step, progress, size, time left, attention reason, placeholder
  path, Jellyfin item ID (placeholder and real), timestamps per step (for the history,
  estimates and the 24 h Ready window), and the retry date for "waiting for release".
- **External systems:**
  - **Seerr API:** requests, status, requester; approve/decline. **Seerr webhook:** request
    created, approved, declined, available.
  - **Radarr / Sonarr v3 API:** movie/series records, root folders, queue
    (`downloadId`, tracked download state), commands (search), queue removal with blocklist.
    **Webhooks:** On Grab, On Import/Download, On Download Failure, On Manual Interaction
    Required, On Movie/Series Delete.
  - **SABnzbd API:** queue (progress, time left, `direct_unpack`), history (post-processing
    status Verifying, Repairing, Extracting, Moving), pause/resume/delete.
  - **qBittorrent Web API:** torrent progress, state, ETA, pause/resume/delete.
  - Downloads are matched to arr items by the download ID the arr app stores (SABnzbd
    `nzo_id`, qBittorrent info hash).
- **Jellyfin side:** library folders, provider-ID lookup (to find the real item after
  import), folder-level refresh, sessions (in-app messages), users (admin flag).
- **Plugin endpoints** (for its own UI only): the tracked items visible to the current user,
  a live update channel (or short polling) for progress, admin actions, push subscription,
  and inbound webhooks.

## Edge cases & errors

- **Download client or arr app unreachable:** cards show "Download client unavailable" or
  "Radarr unavailable" as their state. The last known progress is greyed out. Admins are
  alerted once per outage, not per poll.
- **Seerr user not linked to a Jellyfin user:** the request appears under Others for admins
  (and on the cards for everyone); the requester alert goes to admins only.
- **Request declined or removed in Seerr, or title deleted in Radarr/Sonarr:** the card
  disappears and the placeholder is removed.
- **Release found for a title marked "waiting for release" before the retry date:** it moves
  back to the normal tabs automatically.
- **Import never happens** (download done, but Radarr/Sonarr can't import): "Needs attention:
  import" with the arr app's reason (for admins), a generic reason for users. The placeholder
  stays.
- **Real item imported but Jellyfin doesn't index it** (wrong library mapping, scan failed):
  no "ready" alert. The card shows "Imported, waiting for Jellyfin". Admins are alerted after
  a timeout. The placeholder stays until the real item is found, so the title never vanishes.
- **Two Jellyfin entries for a moment** (placeholder and real item) are acceptable only
  between import and cleanup, and only for a short time.
- **Season packs vs single episodes**, and episodes of one season in different download
  clients: one card per season, counts per state.
- **Same title requested twice or by two users:** one card. Both requesters count as owners
  and both get the alert.
- **Plugin restart or Jellyfin restart:** tracked items are rebuilt from Seerr and the arr
  apps. The cleanup check runs at start.
- **Plugin uninstalled or disabled:** documented cleanup that removes the placeholder folder
  from the libraries and deletes the placeholders.
- **No HTTPS:** web push is disabled, with an explanation; in-app messages still work.
- **Very short downloads without a request** (finished within the grace period): card only, no
  placeholder.
- **Unpacking estimate without history:** no number shown.

## Out of scope (v1)

- Progress bars on **TV apps** (Android TV, Swiftfin, Findroid, Roku…). Planned for later,
  for example by drawing progress into poster images on the server.
- Direct support for download clients other than **SABnzbd and qBittorrent** (v2: NZBGet and
  others, marked untested).
- **Several Radarr/Sonarr/SABnzbd/qBittorrent instances**: the reference setup runs exactly one
  Radarr, one Sonarr, one SABnzbd and one qBittorrent.
- Push to the **official Jellyfin apps while closed** (not possible, see Notifications).
- Making requests (that stays in Seerr and its frontends such as JE or Moonfin).
- A detail-page progress panel (variant A's detail view) and the standalone chain timeline
  layout of variant C; the chain steps live on the cards instead.
- Showing "missing" episodes or anything not requested.
- Any dependency on, or contribution to, Jellyfin Enhanced.
- Creating the GitHub repository and publishing releases (done by the maintainer later; final project
  name still open).

## Planned for version 2

Asked for by the maintainer on 2026-12-11. Not built in v1.

- **Manual import on the Downloads page.** When Radarr or Sonarr cannot import a finished
  download by itself (a card with "Import needs attention"), an admin can do the manual import
  from that card inside Jellyfin. It shows the same information and offers the same choices as
  the manual import in Radarr/Sonarr (files, matched title, season and episodes, quality,
  language, release group, the rejection reasons) and works the same way, through their API.
  Design below, for review; not built.
- **Open in Radarr or Sonarr.** Every film and series gets an entry in its item menu that opens it
  directly in Radarr or Sonarr: either its film or series page, or its activity page there.
  *Built (2026-12-11):* Jellyfin's own item menu (the "…" on a film, series, season or episode
  page or poster) gets "Open in Radarr/Sonarr" and "Radarr/Sonarr activity" for admins, when
  Radarr/Sonarr has the title (one lookup by TMDB/TVDB id when the menu opens). On the Downloads
  page, each admin card's "…" menu has "Open in Radarr/Sonarr" and, while it downloads, "Open
  Radarr/Sonarr queue". The addresses come from optional settings "Radarr/Sonarr address for
  links" (as admins' browsers reach them); empty means the connection URL. Only admins get the
  links, and the server builds them from those settings and Radarr/Sonarr's own ids.

### Manual import: design (2026-12-11, for review)

Checked against the test stack's Radarr (Big Buck Bunny, rejected as "Sample"; Cosmos Laundromat,
"not found in the grabbed release"). Only reading calls and the re-check were run; the import
command itself was not sent.

**Where.** A card on Active with "Import needs attention" (Radarr/Sonarr `importBlocked` or
`importPending` with a message) gets **"Import manually…"** for admins, as its main button. It
opens a dialog on the Downloads page, like Radarr/Sonarr's own manual import, for that one
download.

**What the dialog shows**, one row per file of the download, from
`GET /api/v3/manualimport?downloadId=<id>&filterExistingFiles=true`:
- file name (relative path) and size;
- matched title: the film (Radarr) or series, season and episodes (Sonarr);
- quality (for example WEBDL-480p), languages, release group;
- the **rejection reasons** in plain words (for example "Sample", "not found in the grabbed
  release"), marked as permanent or temporary;
- a checkbox per file; files with a permanent rejection start unticked.

**What can be changed per row**, with choices the server reads from Radarr/Sonarr (never free
text that is sent on as an address or path):
- the film (search among Radarr's films), or the series, season and episodes (Sonarr's
  episodes of that series);
- quality (`/api/v3/qualitydefinition`), languages (`/api/v3/language`), release group (text,
  length-limited, sent as data only).
After a change the server asks Radarr/Sonarr to re-check the rows (`POST /api/v3/manualimport`
with the changed rows; it answers with fresh rejections and changes nothing), so the dialog shows
what Radarr/Sonarr would say before importing.

**Import.** "Import" with a confirmation ("Import 1 file into Cosmos Laundromat (2015)? Radarr moves
or copies it as set in Radarr.") sends `POST /api/v3/command` with `name: "ManualImport"`,
`importMode: "auto"` and the ticked rows (`path`, `movieId` or `seriesId` + `episodeIds`,
`quality`, `languages`, `releaseGroup`, `downloadId`, `indexerFlags`). The card follows the
command (`GET /api/v3/command/<id>`) and then the usual import steps; the result shows on the
card like other actions.

**Security.**
- Admin only (elevation policy), like the other actions.
- **The browser never sends a path.** The server keeps the candidate list it fetched for that
  download (by card key and download id, a few minutes) and the browser refers to rows by their
  index there; the server fills in the paths. A row whose path is not under the download's
  output path from the queue is refused.
- Film, series, episode, quality and language choices are ids the server checks against what
  Radarr/Sonarr returned; anything else is refused.
- Non-admins never see paths or release names (as now).

**Open questions for the maintainer.**
1. Import mode: always "auto" (Radarr/Sonarr's own setting: move for Usenet, copy or hardlink
   for torrents), or a choice in the dialog like in Radarr/Sonarr (move / copy)?
2. Imports into a different title than the one requested (the "wrong film" case): allowed, or
   only into the card's own title? Allowing it is more flexible; restricting it avoids mistakes.
3. Rows with a permanent rejection such as "Sample": importable after ticking them (Radarr allows
   it), or hidden?
4. Downloads without a card (only in the Radarr/Sonarr queue, not tracked): out of scope, or a
   small "Queue problems" list for admins?
5. Season packs with many files: is one dialog with all episodes fine, or should it group by
   season?

## Confirmed by the maintainer after the draft

- Admin actions besides "blocklist and search again": search again without blocklisting,
  pause, resume and remove.
- Admins get an alert for each new request waiting for approval.

## Assumptions (not confirmed by the maintainer)

- "Mark as waiting for release" is admin-only.
- Downloads without a Seerr request appear under Others for admins. Their ready alert goes to admins only,
  since there is no requester.
- Home row: the user's own titles first. Clicking a poster opens the Downloads page at that
  card.
- The community plugins File Transformation and Plugin Pages are prerequisites.
- The definition of "released" (above), including partly aired seasons.

## Open questions

Each has a fallback, so v1 does not block on it. All must be checked early in planning.

1. **Seerr and the placeholder (least proven part).** The placeholder is a Jellyfin item with
   the title's TMDB ID, in a library Seerr syncs. Seerr may then mark the request "Available"
   and send its own availability notice too early. To check first. Fallbacks: a placeholder
   naming or metadata that Seerr does not match, keeping placeholders in a library that Seerr
   does not sync (losing "in the main library"), or no placeholders.
2. **Placeholder next to an existing series folder:** can a placeholder folder for a new
   season, or a new show, sit in a second library path without Jellyfin merging or
   duplicating it badly? Fallback: no placeholders for shows; cards only.
3. **Folder-only refresh:** does Jellyfin 10.11 refresh a single folder reliably via its API?
   Fallback: refresh only the matching library.
4. **Root folder ↔ library mapping:** whether the reference setup's "movies / anime movies / series / anime
   series" are root folders or quality profiles. Fallback: mapping by root folder, with
   profiles as an optional rule.
5. **Who adds the placeholder path to a library:** the plugin via the API on the admin's click
   (preferred), or the admin by hand following instructions.
6. **Plugin-owned service worker for web push** next to Jellyfin Web's own. Fallback: in-app
   messages and browser notifications while the page is open.
7. **Download ID matching** for SABnzbd (`nzo_id`) and qBittorrent (hash), and the exact
   Radarr/Sonarr calls for "remove + blocklist + search again". To be confirmed against a live
   system.
8. **Jellyfin Enhanced settings:** the exact name and location of its download-progress
   settings, for the coexistence notice. Read from JE's current docs or UI.
9. **KefinTweaks theming:** which CSS variables and classes its themes expose. Fallback:
   Jellyfin Web's own theme classes.
10. **Seerr ↔ Jellyfin user mapping:** confirm Seerr exposes the Jellyfin user ID of the
    requester. Own-first ordering, the requester alert and hidden names depend on it.
11. **Unpack estimate data:** whether SABnzbd's history (`stage_log`, `action_line`) gives
    durations or live progress. Fallback: the plugin measures the status-change times itself.
12. **Target Jellyfin version** on the reference server (10.11.x or newer); checked in testing.
13. **"Released" for shows and edge cases** (digital vs physical release, Radarr minimum
    availability set to "announced"). Default as described in Behaviour.
14. **Final project name.**
15. **"Remove request" on a partly downloaded season:** Seerr keeps the season "partly available"
    and refuses a new request for it. Should the plugin also clear the title's media entry in
    Seerr (which resets Seerr's status for every season of that show), or leave it as is?

## Acceptance criteria

**Downloads page**
- [ ] A signed-in non-admin user sees "Downloads" in the sidebar, with Active, Requested,
      Not found, Waiting for release and Ready tabs, listing only their own requests. An admin sees the
      same tabs with an All / Mine / Others switch, starting on All with own requests first.
- [ ] Every user sees every title of the libraries they can open on the poster bars and the home
      row. A non-admin sees no requester names there; the admin's Others view shows them. The
      server response for the non-admin contains no requester names, release names or file paths.
- [ ] A user without access to one library gets no title of that library from the server: not
      on the home row, the poster bars, the Downloads page or its count, and no alert for it.
      Admins still see every title.
- [ ] A season card shows "N of M episodes done" and at most two states, the majority state
      first. No "missing" state appears anywhere.
- [ ] A finished item is on Ready with a working Play button, and gone after 24 hours.
- [ ] A failed download shows "Needs attention" with a reason for all users and action
      buttons for admins only. Calling an admin action endpoint as a non-admin is rejected by
      the server.
- [ ] An approved, released film that Radarr has searched for 30 days without a release is on
      Not found (not on Active, no alert, no placeholder). "Keep waiting 6 months" moves it to
      Waiting with that retry date. "Remove request" leaves the film unmonitored in Radarr with
      its files, deletes the Seerr request, removes the card, and the film can be requested again.
- [ ] "Blocklist and search again" on a Radarr download removes the release, blocklists it
      in Radarr, and a new search starts. The result is shown on the card.
- [ ] "Mark as waiting for release, retry in 20 days" moves the card to Waiting for release,
      removes its placeholder and shows the retry date.
- [ ] Admins can approve and decline a pending Seerr request from the page; the result is
      visible in Seerr.
- [ ] During unpacking, the card shows "about N min (estimate)" only after enough past jobs,
      otherwise just "Unpacking".

**Placeholders**
- [ ] Approving a released film in Seerr creates a placeholder with correct title and cover in
      the matching Jellyfin library (for example anime movies → Anime Movies library), before
      the download starts.
- [ ] An approved, unreleased film gets no placeholder and appears on Waiting for release.
- [ ] A download added directly in Radarr gets a card, and a placeholder only if it is still
      running after 30 seconds. A download that finishes within 30 seconds gets no
      placeholder.
- [ ] An upgrade of a film already in Jellyfin gets no placeholder; its existing poster
      shows the bar.
- [ ] Pressing Play on a placeholder plays the "not ready yet" clip, in Jellyfin Web and in
      one TV app.
- [ ] After import, the placeholder is deleted by the plugin (Radarr/Sonarr never touch it),
      only the affected folder or library is refreshed (no full scan in the Jellyfin logs), and
      the real item appears.
- [ ] **Orphan test:** with a placeholder whose request was declined, one whose title was
      imported while the plugin was stopped, and an unknown file in the placeholder folder,
      the cleanup check removes the two placeholders and leaves the unknown file untouched (it
      is reported to admins instead).

**Speed**
- [ ] With the Downloads page open, a change in SABnzbd or qBittorrent progress is visible
      within 2 seconds (measured, median of 10 samples on the reference setup).
- [ ] A grab in Radarr and an import in Sonarr change the card's step within 5 seconds
      (measured).
- [ ] With no view open and no active downloads, the plugin sends no requests to the download
      clients or the arr apps (apart from webhooks it receives and the scheduled cleanup).

**Notifications**
- [ ] When a requested film becomes playable in Jellyfin, the requester and all admins get an
      in-app message. Users who opted in to web push get a push, also with the browser closed
      (desktop Chrome or Firefox) and on the iPhone Home Screen web app.
- [ ] The alert is sent only after the real Jellyfin item exists, and opens it.
- [ ] A failed download triggers one Discord webhook message to the admin's channel,
      containing only title, state, TMDB poster URL and requester name. With the name setting
      turned off, the message contains no name.

**Security**
- [ ] Apart from the inbound webhook secret shown to admins for copying, no API key,
      password or webhook URL appears in any HTTP response to the browser (admin settings
      included), the injected scripts, or the Jellyfin and plugin logs, checked by
      searching a HAR capture of a full session and the logs for each secret.
- [ ] The plugin's endpoints reject unauthenticated calls, and inbound webhooks without the
      shared secret.
- [ ] No plugin endpoint accepts a URL or host from the client.
- [ ] A title containing HTML/script markup renders as plain text on the page, the poster
      label and in notifications.
- [ ] Setting a webhook target is admin-only, accepts HTTPS only, and does not follow
      redirects.

**Look and coexistence**
- [ ] Switching between two KefinTweaks themes restyles the Downloads page, poster bars and
      home row to match, with no hard-coded background or text colors.
- [ ] With Jellyfin Enhanced installed and its download features on, the plugin settings show
      the notice naming the JE setting to turn off and where it is.

**End-to-end verification**
- [ ] On a test Jellyfin with Seerr, Radarr, Sonarr, SABnzbd and qBittorrent connected:
      1. As a normal user, request a released film in Seerr.
      2. As admin, approve it on the Downloads page. Within seconds a placeholder with cover
         appears in the right movie library, and the card shows "Grabbed", then
         "Downloading" with a progress bar that moves within 2 s of SABnzbd.
      3. Watch the card go through Verifying → Unpacking → Importing.
      4. Confirm the placeholder is replaced by the real film without a full library scan.
      5. Confirm the requester and the admin get a "ready to watch" message (in-app, web push,
         and Discord for the admin).
      6. Press Play on the Ready card and the film plays.
      7. Run the cleanup check and confirm the placeholder folder is empty.
      8. Confirm a HAR capture of the whole session contains no secret.
