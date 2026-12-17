# Download Progress for Jellyfin

A Jellyfin server plugin that shows where every requested film or show stands, inside Jellyfin. It follows each
request from Seerr through Radarr/Sonarr and SABnzbd/qBittorrent, then the import, up to "ready to watch".

- A **Downloads** page in the sidebar with the tabs *Active*, *Requested*, *Waiting* and *Ready*. Each card shows
  where its title stands on one chain: Requested › Approved › Searching › Downloading › Unpacking › Importing ›
  Adding to Jellyfin › Ready; the step pill slides along as it moves. Released titles searched for 30 days
  (adjustable) without a release stay on *Active* in a *Not found* section. Poster and title open the title in
  Jellyfin when it is there; small round buttons open it in Jellyfin, Radarr/Sonarr (and their queue) or the
  download client. Users see their own requests there; admins see everyone's, with an All / Mine / Others switch.
- **Release dates for films** on *Waiting*: a film is expected on its digital release, else its physical one,
  never on its cinema date, and the card says which ("digital release …", "physical release …"). A film with
  neither date says *No digital date yet* with its cinema date as a note, sorts behind the dated titles, and
  keeps waiting for 90 days after its cinema date before it counts as searched for. An optional setting estimates
  the digital release as the cinema date plus a number of days, shown as "estimated". Series are expected on
  their air date.
- A **placeholder** in the right library as soon as a released title is approved. It has the cover and a
  progress bar on the poster, and when played it shows a short "not ready yet" clip. The real file replaces it
  without a full library scan.
- An **"On its way"** row on the home screen and progress bars on posters, for every user and every title in
  the libraries their account can open (other users see no names; titles of other libraries are left out).
  Left to right: importing (with errors), unpacking, downloading, approved, requested, ready, then waiting for
  release by release date (for films the digital or physical one; films without it come last). A ready title
  opens in Jellyfin. Each of these states can be hidden from the row in the settings. Titles nothing searches for ("Not searching") stay off the row unless the setting *Show "Not searching" titles in the
  "On its way" home row* is on.
- **"Ready to watch"** alerts as an in-app message, a web push and an optional Discord or other webhook.
- **Admin actions** on the page: approve or decline (with a choice of root folder and quality profile when Seerr
  offers more than one folder; "Add to Radarr/Sonarr" for a title only in Seerr requests it again for the same
  user), pause or resume, blocklist and search again, remove the download, search again, "search again in" 20 days,
  1 month or 3 months, or "put on hold". On *Not found*: keep waiting 3 months, 6 months or 1 year, or remove the
  request. On a *Not searching* card: "Add to Radarr/Sonarr" (only in Seerr) or "Search" (monitored but never
  searched), and remove the request. *Remove request* deletes the Seerr request and the Radarr/Sonarr entry, but
  only when nothing is downloaded for the title yet. **The plugin never changes monitoring in Radarr/Sonarr and
  never deletes files.** "Scan library" scans one or all Jellyfin libraries, one after the other, and shows each
  scan's progress. Each scan started there, running or still queued, has its own abort button; an aborted scan
  stops where it is and keeps what it already found. A scan started in Jellyfin's own menu cannot be aborted;
  while Jellyfin's scan of all libraries runs, *Stop Jellyfin's full scan* stops it as a whole. A "…"
  next to the tabs searches again for, approves, or (on Requested) removes the requests of all "Not searching"
  titles on the tab at once (titles with downloaded files are skipped).
- **Optional Seerr clean-up:** with *When a title is deleted in Radarr or Sonarr, delete its Seerr request too*
  on, deleting a film or series in Radarr/Sonarr also deletes its Seerr request. Off by default.

API keys and passwords stay on the server. See [SECURITY.md](SECURITY.md).

> **Status:** version 0.5, tested on Jellyfin 12.4 with the Docker test stack in `test/stack`.

## Quick start

You need Jellyfin **12.4**, plus Seerr, Radarr and/or Sonarr, and SABnzbd and/or qBittorrent.

1. In Jellyfin open *Dashboard › Plugins › Repositories* (*Catalog › ⚙* on some versions) and add two repositories.
   Download Progress:

   ```text
   https://raw.githubusercontent.com/Arkaizn/jellyfin-download-progress/main/manifest.json
   ```

   File Transformation and Plugin Pages:

   ```text
   https://www.iamparadox.dev/jellyfin/plugins/manifest.json
   ```

2. In *Catalog* install **Download Progress**, **File Transformation** and **Plugin Pages**.
3. Restart Jellyfin.
4. Open *Dashboard › Plugins › Download Progress*. For Seerr, Radarr, Sonarr, SABnzbd and qBittorrent, enter
   the URL as the Jellyfin server reaches it and the API key (user name and password for qBittorrent). Then
   press *Save* and *Test connection*. Set the placeholder folder, and add the library mappings.
5. Copy the webhook URLs and the secret from that page. Paste them into Seerr (*Settings › Notifications ›
   Webhook*), Radarr and Sonarr (*Settings › Connect › Webhook*).

[Set up](#set-up) explains each step in detail.

## Requirements

- Jellyfin **12.4** (the plugin targets ABI 12.4.0.0, .NET 10).
- These Jellyfin plugins, from IAmParadox27's plugin repository:
  - **File Transformation** 3.0.3.0 or newer: injects the poster bars and the home row.
  - **Plugin Pages** 3.0.3.0 or newer: adds the Downloads page to the sidebar.
- Seerr, Radarr and Sonarr. Each one is optional, but without Seerr there are no requests, only downloads.
  4K requests in Seerr (its separate 4K Radarr/Sonarr) are not shown.
- SABnzbd and/or qBittorrent for live progress. Downloads in any other client still show up through the
  Radarr/Sonarr queue, refreshed about once a minute.
- Optional: Jellyfin on **HTTPS** and outbound internet for web push.

## Install by hand

The [quick start](#quick-start) installs from the plugin catalog. To build and install by hand instead:

1. Build the plugin. Docker is the only thing needed on the build machine:

   ```sh
   scripts/build.sh build   # writes dist/plugin/Jellyfin.Plugin.DownloadProgress.dll
   ```

2. Copy the DLL into a new folder `Download Progress_0.5.0.0` inside Jellyfin's `plugins` folder,
   for example `/config/plugins/Download Progress_0.5.0.0/` in the official Docker image.
3. Install File Transformation and Plugin Pages from *Dashboard › Plugins › Catalog* (add IAmParadox27's
   repository under *Repositories* first), or unzip their `Release-12.4.0.zip` from GitHub into a folder each
   in `plugins`, as the test stack does.
4. Restart Jellyfin.

## Set up

Open the settings with *Download Progress* in the admin dashboard's menu (under Plugins), or with the gear on the
Downloads page (admins only). The page opens on an *Overview* of what is set up; the navigation on the left
leads to each section.

1. **Connections.** For each service enter the URL as the Jellyfin server reaches it (for example
   `http://radarr:7878`) and its API key, or the user name and password for qBittorrent. Press *Save*, then
   *Test connection*. Keys are write-only: once saved, the page shows only "set".
2. **Downloads page and home row**, **Placeholders in the library** and **Alerts.** Set the **placeholder
   folder**: an absolute path on the Jellyfin server that only this plugin writes to, at least two levels deep
   and never inside a media folder (for example `/data/placeholders`). In these sections you also set the grace
   period for downloads started directly in Radarr/Sonarr (default 30 s), how
   long finished items stay on the Ready tab (default 24 h), after how many days of searching a released title
   shows as *Not found* (default 30), and who gets the "ready to watch" alert. *Estimate a film's digital release
   from its cinema date* (off by default) gives a film without a digital or physical release date an estimated
   digital release, its cinema date plus *Days after the cinema release* (default 60), shown as estimated. If
   your browser reaches Radarr or
   Sonarr at another address than the server does (for example `https://radarr.example.com` instead of
   `http://radarr:7878`), enter it under *address for links*: admins get the Radarr/Sonarr button on each card
   and "Open in Radarr/Sonarr" in Jellyfin's own "…" menu of every film and series that Radarr/Sonarr has. The same
   goes for SABnzbd and qBittorrent (the download client button on cards that are downloading).
3. **Library mappings** (under *Placeholders in the library*). Add one mapping per Radarr/Sonarr root folder: the Jellyfin library it belongs to and the
   same folder as Jellyfin sees it. The page reads the root folders and quality profiles from Radarr and
   Sonarr. A quality profile is only needed when one root folder feeds two libraries, for example anime.
   *Save mappings*, then press **Add placeholder folder** for each library. Jellyfin's library setup does not
   change until you press that button.
4. **Webhooks from Seerr, Radarr and Sonarr** make step changes appear within seconds. Without them the plugin
   still works, but some steps show up only at the next regular check. The settings page shows the URLs and the
   secret, with copy buttons:
   - **Radarr and Sonarr:** *Settings › Connect › + › Webhook*. Use the plugin's Radarr or Sonarr URL, method
     POST, any user name, and the secret as the **password**. Turn on every trigger (the optional Seerr clean-up
     needs *On Movie Delete* / *On Series Delete*).
   - **Seerr:** *Settings › Notifications › Webhook*. Use the plugin's Seerr URL, and set the authorization header
     to `Bearer <secret>`. Turn on *Request Pending Approval, Request Automatically Approved, Request Approved,
     Request Declined, Request Available* and *Request Processing Failed*.

   The page shows the URLs as your browser reaches Jellyfin. If the apps reach it under another address, for
   example `http://jellyfin:8096` between Docker containers, use that address with the same path.
   A webhook call only makes the plugin re-read the real state from the APIs; its content never changes
   anything. *Generate a new secret* replaces the secret; then update all three apps.
5. **Alerts to a chat or phone** (optional).
   - **Discord:** create a webhook in the channel (*Edit Channel › Integrations › Webhooks*) and paste its
     URL.
   - **Other webhook** (ntfy or your own endpoint): HTTPS only. The page asks you to confirm the host by name.
   - **Requester name:** on by default. It sends the requester's name to Discord or the other target, where
     anyone in that channel can read it. Turn the switch off to leave it out.
   - **Send a test alert** sends a sample to your open Jellyfin sessions and to the webhooks.

Alerts never carry API keys, server addresses, links to the server, file paths or release names. A Discord or
webhook alert contains the title, year, state, the public TMDB poster and, if enabled, the requester's name.

### Web push for users

Users turn on alerts on the Downloads page with **Get alerts on this device**. The browser then asks for
permission. Push needs Jellyfin on HTTPS. On an **iPhone or iPad** (iOS 16.4 or newer) it works only after
Jellyfin is added to the Home Screen from Safari and opened from there.

**The official Jellyfin iPhone app (and the other official apps) cannot get a push while closed.** Jellyfin
has no push channel a plugin can use. These apps show the alert as an in-app message while they are open.

### Jellyfin Enhanced

If Jellyfin Enhanced also shows downloads (its poster ring or the Downloads list on its Requests page), the
settings page names the switches to turn off there, so progress shows only once. Its other features, Seerr
requests included, keep working.

## Uninstall

Placeholders are ordinary folders in your libraries. **Uninstalling the plugin in *Dashboard › Plugins* removes
them by itself**: it deletes every placeholder the plugin made and takes the placeholder folders out of every
library, before Jellyfin restarts. Your real films and shows are never touched. A folder that holds a file the
plugin did not write stays (with the plugin's marker file), and the Jellyfin log names it.

- **Disabling** the plugin does not do this. Before you disable it, press *Dashboard › Plugins › Download
  Progress › Maintenance › Before uninstalling › **Remove all placeholders***, which does the same and lists any folder left
  behind.
- Optional, after uninstalling: delete the placeholder folder itself, the plugin's data folder
  (`plugins/configurations/DownloadProgress`, which holds the saved keys) and the webhooks in Seerr, Radarr and
  Sonarr.

If the plugin is already gone, delete the placeholder folder and remove its paths from each library in
*Dashboard › Libraries*.

## Development

- `scripts/build.sh` runs the web tests (vitest), bundles the web client (esbuild), and builds and tests the
  plugin in the .NET 10 SDK container. `scripts/build.sh test` runs only the .NET tests.
- **Other Jellyfin versions:** `JELLYFIN=12.0.0 scripts/build.sh build` (or `test`) compiles against that version
  (build folders under `artifacts/`). Checked on 2026-12-11: 12.0.0 to 12.3.0 and 10.11.9 to 10.11.11 compile and
  pass all tests; builds for 12.0.0 and 10.11.11 load and show the Downloads page on throwaway Jellyfin 12.0 and
  10.11.11 containers. 10.11 needs .NET 9 (chosen automatically). The released zip still targets 12.4 only.
- `test/stack` is a throwaway Docker stack with Jellyfin 12.4, Seerr, Radarr, Sonarr, SABnzbd, qBittorrent, a fake
  indexer, a fake Usenet server and free generated test films. `test/stack/up.sh` starts it;
  `scripts/deploy-test.sh` installs the plugin there.
- **Release:** raise `<Version>` in `Directory.Build.props` and `version` and `changelog` in `build.yaml`, then
  run `scripts/build.sh package`. It writes `dist/download-progress_<version>.zip` and adds the version, with
  the zip's MD5 checksum, to `manifest.json`. Upload exactly that zip to a GitHub release tagged `v<version>`,
  then commit and push `manifest.json`.
- `test/e2e/*.py` are end-to-end checks against that stack; browser checks run headless through
  `scripts/browser.sh`. `test/e2e/latency.py` measures the latency documented in [docs/latency.md](docs/latency.md),
  and `test/e2e/har_scan.py` searches a recorded session and the logs for every secret.
- Design: [docs/specs/001-jellyfin-download-progress.md](docs/specs/001-jellyfin-download-progress.md);
  research: [docs/research](docs/research).
