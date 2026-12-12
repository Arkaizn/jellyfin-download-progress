# 002 · Downloads page redesign (version 0.4)

Status: built in 0.4.0.0, 2026-12-13 · Decisions and their sources: [`002-decisions.md`](002-decisions.md)
· Look and behaviour: the accepted clickable mockup (rounds 1-15, desktop and phone view; kept outside
the repository)

## Summary

Version 0.3 shows every download in Jellyfin, but the Downloads page makes people work: links to Jellyfin,
Radarr/Sonarr and the download client are buried in a "…" menu, every running card carries heavy
"Blocklist" / "Remove" buttons, the step chain shows a "Grabbed" step that is never there for long, a
separate "Not found" tab splits searching titles from the rest, success notes pile up under the cards, and
some admin actions change monitoring in Radarr/Sonarr behind the admin's back.

Version 0.4 rebuilds the Downloads page after the accepted mockup, with the server functions it
needs: quick-open pills, a new step chain with a sliding step pill, four tabs, clear "not searching"
cases, an Approve with a root folder choice, per-library scans with a percent, a reordered "On its way"
home row, and a set of fixes (double episodes, Esc, dialog focus, stray "Scan now"). One rule runs
through all of it: **the plugin never changes monitoring in Radarr/Sonarr, and never deletes files.**

## Goals

1. Everything the admin needs about one title is one click away from its card: the Jellyfin item, the
   Radarr/Sonarr page and queue, the download client, the release calendar.
2. A healthy download looks calm; a download in trouble shows its problem and the way out at once.
3. The step chain and the tabs say exactly where a title is, and changes are visible as they happen.
4. Admin actions do what their label says and nothing more: no hidden monitoring changes, no file
   deletion, no success chatter, errors always visible.
5. The page matches the active Jellyfin theme and works the same on desktop and phone (touch).

## Behaviour

### Card layout (all tabs)

- **Head:** title line = title (a link), then greyed size ("3.4 GB of 7.8 GB", Active only) and, for
  seasons, the greyed "next episode <date>" (moves to its own line when the title line is full). The step
  chain sits on its own line under the title line. Top right: the quick-open pills, then the time note
  ("21 min left", "about 3 min (estimate)", "searching for 47 days", "expected <date>", "next try <date>",
  "on hold, not searching").
- The title line keeps clear exactly the room the pills need at their widest (a pill opened with both
  targets plus 12 px), so an open pill never covers the title or the size.
- No status badge, no "Requested by" line, no release line. Season cards keep their episode counts
  ("3 of 8 episodes done · 2 downloading · 3 waiting") and the "Show N episodes" list.
- **Poster and title** open the item's Jellyfin details page when there is a real item: a ready film →
  the film; a ready season → the season page; a title whose film or series is already in Jellyfin → that
  film or series. Placeholders are never linked. No real item → poster and title are not links.

### Step chain

- Steps, left to right: **Requested › Approved › Searching › Downloading › Unpacking › Importing ›
  Adding to Jellyfin › Ready**. "Searching" replaces "Grabbed". The separators "›" are outside the pills.
- The current step is a pill holding only its word, centred. Colours come from the Jellyfin palette:
  working (neutral, outlined), waiting (grey), done (green), warning (amber), problem (red, filled).
- Where each state sits:

  | State | Step | Pill text | Colour |
  |---|---|---|---|
  | Pending approval | Requested | Waiting for approval | waiting |
  | Approved in Seerr, not yet in Radarr/Sonarr (before it counts as "Only in Seerr") | Approved | Approved | working |
  | Not searching: only in Seerr | Approved | Only in Seerr | amber |
  | Not searching: in Radarr/Sonarr, not monitored | Approved | In Radarr, not monitored / In Sonarr, not monitored | amber |
  | Not searching: monitored but missing, no search started | Approved | In Radarr, missing / In Sonarr, missing | amber |
  | Searching | Searching | Searching | working |
  | Waiting for release / on hold | Searching | Waiting for release / On hold | waiting / amber |
  | Searched longer than NotFoundAfterDays | Searching | Not found | amber |
  | Grabbed (release sent, nothing loaded yet) | Downloading | Downloading (no separate grabbed state is shown, decision 4) | working |
  | Downloading / paused / stalled / no progress | Downloading | Downloading / Paused / Stalled / No progress | working / amber |
  | Download failed | Downloading | Download failed | problem |
  | Verifying, repairing, unpacking | Unpacking | Unpacking | working |
  | Importing / import blocked | Importing | Importing / Import needs attention | working / problem |
  | Imported, waiting for Jellyfin | Adding to Jellyfin | Adding to Jellyfin | working |
  | Imported, not in Jellyfin yet (scans did not find it) | Adding to Jellyfin | Imported, not in Jellyfin yet | problem |
  | Download client not reachable | the step it was on | Download client not reachable | problem |
  | Radarr or Sonarr not reachable | the step it was on | Radarr or Sonarr not reachable | problem |
  | Ready | Ready | Ready | done |

- "Ready" only when the item is really in Jellyfin (indexed), never when the download or import ends.
- **Stalled:** the download client reports the download as stalled (qBittorrent). **No progress:** the
  downloaded bytes have not grown for 30 minutes while the item is downloading (any client).
- **Step changes slide:** whenever a card's pill moves to another step, or changes its width in place
  (Downloading → Paused / Download failed), the pill outline slides and reshapes from the old position
  to the new one in 240 ms with an ease-out curve; the word appears in place. This runs on every change
  the page receives, in both directions, for jumps of several steps and into or out of problem pills.
  It is skipped for `prefers-reduced-motion`. A hover text on each step explains it.

### Tabs

- Four tabs, always shown, also when empty: **Active, Requested, Waiting, Ready**, each with its count.
  The "Not found" tab is gone.
- **Active:** everything that is moving or needs attention after approval: searching titles (approved,
  monitored, nothing grabbed yet), downloads, unpacking, importing, adding to Jellyfin, problems. Titles
  that searched longer than **NotFoundAfterDays** (setting, default 30) stay on Active in their own
  section **"Not found (n)"** at the bottom.
- **Requested:** what waits for an admin: section "Needs approval" and section "Not searching".
- **Waiting:** sorted by expected release date, soonest first, in a section "By release date"; titles
  without a date in a section **"No release date yet"** below (next try first, on hold last).
- **Ready:** unchanged (newest first).
- Admins keep the scope pills All / Mine / Others and the tab "…" menu (Search again for all, Approve all,
  Remove all requests). A normal user sees only their own titles and no admin controls.

### Quick-open pills

- Round icon buttons at the top right of the card. On hover (or keyboard focus) a pill grows to the left
  and shows the software name: **Jellyfin**, **Radarr**, **Sonarr**, **SABnzbd**, **qBittorrent**, and
  **Calendar** on Waiting cards with a release date. 280 ms, eased; neighbours are pushed aside, nothing
  is covered. Screen readers hear "Open in Radarr" etc.
- Which pills: Jellyfin (when the card has a real item, same rule as the poster); Radarr/Sonarr (admins,
  when the title is in Radarr/Sonarr); the download client (admins, while a download exists); Calendar
  (Waiting cards with a date, only when Jellyfin Enhanced's Calendar page is on; opens that calendar
  at the current month, because it takes no date from the address).
- **Two targets:** the Radarr/Sonarr pill on a running download has a second target, its **Queue**. The
  first click opens a "Queue" segment to the left of the same pill ("Queue | Radarr"); a click on either
  segment opens that target. With one target a click opens it directly.
- Each pill has an invisible hit area larger than the icon (half the icon height above and below, to the
  middle of the gap sideways), so it reacts before the pointer is exactly on the icon. Moving from the
  icon into the opened pill never closes it. Esc and a click outside close it.
- **Touch (phone):** no hover growth; the first tap opens the pill (and the second segment), the second
  tap opens the target.
- Radarr/Sonarr links use the existing "address for links" settings. **New settings:** "SABnzbd address
  for links" and "qBittorrent address for links"; empty → the address the plugin uses to talk to the
  client. Logos are the projects' own (Radarr, Sonarr, SABnzbd, qBittorrent) and Jellyfin's icon.

### Admin buttons on the card

- Order on every card: buttons first (red ones last among them), then a drop-down at the far right.
- **Healthy running cards** (downloading, starting download, unpacking, importing, paused): only
  Pause/Resume, plus "…" (three dots) holding "Blocklist and search" and "Remove download".
- **Problem cards** (download failed, import needs attention, stalled, no progress): real buttons,
  "Retry (blocklist and search)" first, then Pause/Resume where it applies, then "Remove download".
  "Import needs attention" adds "Open Radarr queue" / "Open Sonarr queue" (with the logo) before Retry.
- **Adding to Jellyfin:** "Scan now" (scans that title's folder). "Scan now" appears on no other card.
- **Searching / Waiting:** "Search again" (Waiting: "Search now"), "Put on hold", and the drop-down
  **"Search again in ▾"** (20 days / 1 month / 3 months).
- **Not found (on Active):** "Search again", "Remove request", and the drop-down **"Keep waiting ▾"**
  (3 months / 6 months / 1 year: moves to Waiting and searches again then).
- **Requested, pending:** "Approve" and "Decline".
- **Not searching:** "Only in Seerr" → "Add to Radarr" / "Add to Sonarr" and "Remove request".
  "Missing" → "Search" (starts a search, nothing else) and "Remove request". "Not monitored" → **no
  buttons**: only the label and the Radarr/Sonarr pill to open it there.
- Titles only in Radarr/Sonarr (no Seerr request) get "Remove from Radarr" / "Remove from Sonarr"
  instead of "Remove request", with the same no-files rule.
- **Risky buttons** (Blocklist, Remove, Decline) look like the other buttons at rest; their text turns
  orange (Blocklist) or red (Remove, Decline) only on hover or keyboard focus. Their confirm dialog's
  confirm button names the action ("Remove download", "Blocklist and search") and is filled orange/red;
  this is also the warning on touch devices.
- **Confirm dialogs:** Cancel has the focus but looks grey from the moment the dialog opens; only the
  confirm button is coloured. The blue focus look stays for keyboard focus only. Same fix on the card
  buttons (no blue "stuck" look after a mouse click).
- **Busy and results:** while an action runs, the clicked button (or its drop-down button) shows a
  spinner and the card's buttons are disabled. **No success text** ("Working…", "Done: …") under the card.
  **Errors** show under the card in the error style and stay until the next action on that card. A card
  that leaves the open tab because of the action gets a short toast "<title> moved to <tab>."
- Drop-downs and menus close on Esc (also when the focus is on their toggle button) and on a click
  outside.

### Approve with a root folder choice

- When Seerr has **more than one target** for the request's kind (film → Radarr, show → Sonarr), Approve
  opens a dialog: "Approve the request for <title>? Download it into:" with one radio option per root
  folder (name and path), Seerr's suggestion preselected and marked "(suggested)" (the anime folder for
  anime), and below it a **quality profile** choice with every profile of that server, preset to the chosen
  folder's default profile (Seerr's anime profile for the anime folder, the server's default profile for the
  others) and marked "(default for this folder)". Any other profile can be picked before confirming; picking
  another folder presets that folder's default again. "Approve" approves into the chosen folder with the chosen
  profile; a folder or profile Seerr no longer offers is refused with "… no longer offered by Seerr. Open the
  dialog again."
- With **one target**, Approve shows the plain confirm and approves directly with the folder's default
  profile (several profiles alone do not open the dialog).
- "Add to Radarr / Sonarr" on an "Only in Seerr" card uses the same choice rule. Seerr cannot send an approved request
  again (retry, edit and approve answer 409 for it), so the plugin deletes the request and makes it again for
  the same user and seasons with the chosen folder and profile; Seerr approves and sends it as usual. For a
  season, the other seasons of the same show that are also only in Seerr go along. If Seerr
  refuses the new request, the card says so: "The old Seerr request was removed, but Seerr did not take the new
  one (…). Request the title again in Seerr."

### Monitoring and removal rule

- The plugin **never** changes monitoring in Radarr or Sonarr, in any action. An unmonitored title stays
  unmonitored.
- **"Search"** (missing titles) and "Search again" only ask Radarr/Sonarr to search.
- **"Remove request"** deletes the Seerr request(s) for the card and the Radarr/Sonarr entry (film, or the
  series for a season card), but **only when nothing is downloaded for it**: no file for the film, no
  episode file in the series. It never deletes files. When files exist it changes nothing and the card
  shows the error **"Can't delete, there are already downloaded files."** On an "Only in Seerr" card only
  the Seerr request goes. The confirm text says exactly this ("The Seerr request and the Sonarr entry are
  deleted. Only works when nothing is downloaded for it yet. Files are never deleted.").
- **Season cards:** the Sonarr entry is the whole series. It is deleted only when the series has no episode
  file **and** no other season of it is tracked by the plugin (requested, searching, downloading). If other
  seasons are tracked but nothing has files, the action changes nothing and the card shows the error
  **"Can't delete: other seasons of this show are still on their way, and removing it here would stop
  them too. Remove this season in Sonarr or Seerr yourself."**
- "Remove all requests" in the tab menu skips titles with files and reports how many it skipped.
- This replaces what `AdminActions.RemoveRequestAsync` does today (it turns monitoring off) and the
  current "Stop searching" action.

### Library scans

- **Automatic:** unchanged in scope: after an import, the plugin scans only that title's folder (the
  existing import scans), never a whole library.
- **"Scan library ▾"** (admins, top of the page): Movies, Shows, … (every Jellyfin library) and
  "All libraries". Several libraries can be started one after another; each running scan shows as its
  own chip under the buttons: "<library>: 36 % · 0:04" with a thin progress line, then "<library>: done
  (0:07)" for a few seconds. Starting a library that is already scanning does nothing. Nothing is shown
  when no scan runs.
- The percent is Jellyfin's own per-library refresh progress (confirmed on Jellyfin 12.4 on the test
  stack: `/Library/VirtualFolders` reports `RefreshStatus` "Active" and `RefreshProgress` 0-100 per
  library while it scans). If a library reports no percent, its chip shows "scanning…" with the time.

### "On its way" home row

- Order, left to right: **running** items (importing / adding to Jellyfin / problems, then unpacking,
  then downloading and starting download), **Approved** (searching and not searching), **Requested**
  (pending approval), **Ready**, then **"No release yet"** (waiting for release) at the far right,
  soonest date first. Within a group own titles first.
- "Not searching" items show only when the existing setting `ShowNotSearchedInHomeRow` is on (as today).
  "Not found" items (past NotFoundAfterDays) are not shown in the row (as today, when they had their own tab).
- A click on a **ready** item opens it in Jellyfin (its details page), for everyone. Other items keep
  today's target (Downloads page for own titles and admins, the real item for others).
- Items waiting for a release show the expected date on their poster label.
- The "hide states" setting follows the new groups; a saved "Grabbed" counts as "Downloading".

### Themes and phone

- All colours come from the Jellyfin palette variables, so the page follows the active theme; checked
  with the default theme and two KefinTweaks skins on the test Jellyfin.
- The plugin's own card buttons get `box-shadow: none; filter: none`, scoped to the plugin, so skins or
  user CSS cannot put a heavy shadow on them (seen on the maintainer's server on Ready cards).
- Phone width (≤ 40em): the pills sit in the flow under the title, no sideways scrolling, touch
  behaviour as above.

### Fixes that ship with 0.4

- **Double-episode files:** a file that holds several episodes (Jellyfin `IndexNumber` to
  `IndexNumberEnd`) counts every episode it holds as in Jellyfin (today only the first, so a season can
  stay on "Imported, not in Jellyfin yet", for example 37 of 50). Placeholder poster bars count the same
  way.
- Esc closes the "…" menu also when the focus is on its toggle.
- Confirm dialog focus look (see above).
- "Scan now" only on "Adding to Jellyfin" cards (today any card with a left-over scan state shows it).

## Data & interfaces

- **Step model** (`Tracking/Step.cs`, `TrackedItem`): states stay, chain position changes as in the table.
  New attention reasons: `Missing` (monitored, released, no file, no search started), `Stalled`,
  `NoProgress`. `NotInArr` / `NotMonitored` / `Missing` are the "not searching" reasons.
- **`TrackedItem.Tab`:** `Tab.NotFound` is removed. Searching (and not-found) → Active; pending approval
  and not searching → Requested; waiting for release / on hold → Waiting; ready → Ready; other problems →
  Active.
- **Downloads API** (`DownloadsController`, `DownloadsDtos`): cards carry the chain position and pill
  text inputs, `NotFound` (bool or attention), Radarr/Sonarr page and queue links, download client link,
  expected release date; tab counts for four tabs. Admin details stay admin-only.
- **Admin actions** (`AdminActions`, `AdminActionsController`): `Approve` takes an optional root folder;
  new `AddToArr` (optional root folder) and `SearchMissing`; `RemoveRequest` gets the no-files rule and
  the fixed error text; "Stop searching" becomes `RemoveFromArr`. New read endpoint: the approve targets
  for a card (folders with name, path, default profile, suggestion).
- **Seerr:** approve with root folder and profile; retry a request into Radarr/Sonarr ("Add to");
  delete requests; read the Radarr/Sonarr server settings for targets.
- **Radarr/Sonarr:** search commands; movie/series/episode file presence; delete movie/series without
  files; `lastSearchTime` (or the equivalent) for "missing"; queue links. No monitoring writes.
- **Jellyfin:** library list and per-library refresh progress (`/Library/VirtualFolders`); refresh one
  library or all; item details for links; episode `IndexNumber` / `IndexNumberEnd`.
- **Settings** (`PluginConfiguration`, settings page): new `SabnzbdLinkUrl`, `QbittorrentLinkUrl`;
  `NotFoundAfterDays` stays (now "after how many days a searching title shows as Not found");
  `HiddenRowStates` uses the new home row groups.
- **Web client** (`web/src`: `page.ts`, `format.ts`, `homerow.ts`, `client.css`, new pieces for pills,
  dialogs, scans): built from the mockup's markup and CSS; the mockup itself stays untouched.

## Edge cases & errors

- Library access (decision 45): a normal user never sees a card of a title that goes into a library they
  cannot open: not on the Downloads page, not in the "On its way" row, not in the counters or alerts. The
  library comes from Jellyfin's own item when there is one, else from the Radarr/Sonarr root folder through the
  library mappings (the film or series a new season belongs to also counts). A known library the user cannot open
  hides the card from them, except their own request: the requester keeps that card with the note "This title
  goes (went, once ready) into a library you don't have access to. Ask the admin for access." (no library name),
  no poster or title link, no Jellyfin pill, not counted in their badge, no alerts. When the library cannot be told yet (pending approval, no
  Radarr/Sonarr entry, or no mapping), the title's requesters see their own card (title, poster, state) and
  other users with limited access do not. Admins see everything.
- A card with no real Jellyfin item: no poster/title link, no Jellyfin pill.
- Placeholder only: never linked, also not from the home row's ready rule.
- A season whose series has files in other seasons: "Remove request" fails with the files error.
- Seerr or Radarr/Sonarr unreachable while acting: the action fails with an error on the card; nothing is
  half-done that the plugin can avoid (no Seerr delete before the Arr check passed).
- Seerr has no target for the kind (no Radarr or no Sonarr set up): Approve shows the plain confirm and
  Seerr's own error, if any, shows on the card.
- Approve targets change between opening the dialog and confirming: the server checks the folder still
  exists and fails with an error otherwise.
- Two admins act on the same card: the second gets the server's answer (error or a card that already
  moved); no double removal.
- A library scan fails or Jellyfin restarts mid-scan: the chip ends when the library reports idle again;
  no percent → "scanning…".
- Step changes while a pill is open or a dialog is up: the card redraws, the slide still runs, open
  dialogs stay.
- Old saved home row settings with "Grabbed": treated as "Downloading".
- Empty tabs show their existing empty text.
- Many cards: pills, slides and scans must not slow the page noticeably (the existing update cadence
  stays: the server aims to show a change within 2 s; the page polls every 1 s while something moves,
  5 s when calm, 30 s when idle).

## Out of scope

- Changing monitoring in Radarr/Sonarr, deleting files, or any "Stop searching" that unmonitors.
- A setting to show risky buttons always (that switch was a mockup comparison only).
- Links to placeholders.
- New download clients, new notification channels, changes to alerts.
- Changes to the placeholder system other than the double-episode count.
- The mockup's panel switches (case labels, link placeholders, step demo): mockup only.

## Open questions

None. (Answered in the plan, checked on the test stack: Radarr `lastSearchTime` per film and Sonarr
`lastSearchTime` per episode tell "missing, never searched" apart; Seerr's targets are the root folders of
its default non-4K server; the folder profile rule is decision 26.)

## Acceptance criteria

1. The chain reads Requested › Approved › Searching › Downloading › Unpacking › Importing › Adding to
   Jellyfin › Ready on every card; the current step is a pill with only its word, centred; states sit as
   in the table above.
2. A step change received by an open page slides the pill (240 ms, ease-out) forwards, backwards, over
   several steps and into/out of problem pills; nothing slides with reduced motion.
3. Exactly four tabs (Active, Requested, Waiting, Ready) show, also when empty; searching titles are on
   Active; a title past NotFoundAfterDays shows on Active in the "Not found" section with an amber
   "Not found" pill and Search again / Remove request / Keep waiting ▾.
4. Waiting is sorted by release date with a "No release date yet" section below.
5. Poster, title and Jellyfin pill open the real Jellyfin item per the link rule; placeholders are never
   linked; Radarr/Sonarr pill with Queue segment, client pill and Calendar pill open their targets; hover,
   hit area and touch behave as described.
6. Healthy running cards show Pause/Resume + "…"; problem cards show Retry first and Remove download;
   "Scan now" shows only on "Adding to Jellyfin" cards.
7. No action anywhere changes monitoring in Radarr or Sonarr (the monitored flags of every movie, series,
   season and episode on the test Radarr/Sonarr are the same before and after running every action);
   "Remove request" on a title with files leaves Seerr and Radarr/Sonarr untouched and shows "Can't
   delete, there are already downloaded files."; without files it removes the Seerr request and the
   Radarr/Sonarr entry and no file.
8. Approve shows the folder choice only with more than one target, preselects Seerr's suggestion and that
   folder's default profile, lets any profile of the server be picked, and the request lands in the chosen
   folder with the chosen profile.
9. After an action no success text appears under the card; the clicked button shows a spinner while it
   runs; errors stay on the card; a card leaving the tab gets the "moved to" toast.
10. Esc closes every menu and drop-down; Cancel in confirm dialogs is grey on open; risky buttons are
    neutral at rest and coloured on hover/focus.
11. "Scan library" runs several library scans at once, each chip with Jellyfin's per-library percent and
    time; nothing shows when no scan runs.
12. The home row orders running, Approved, Requested, Ready, No release yet; a ready item opens in
    Jellyfin; waiting items show their date.
13. A double-episode file counts both episodes; a unit test covers `IndexNumber`..`IndexNumberEnd`; a
    season with double-episode files reaches Ready and its placeholder bar counts them.
14. New "SABnzbd/qBittorrent address for links" settings are saved and used by the client pill.
15. The page follows the default theme and two KefinTweaks skins (screenshots), the card buttons have no
    box-shadow/filter, and the phone width (390 px) has no sideways scroll.
16. **End to end:** on the Docker test stack with 0.4 installed:
    - Request a film and a show season in Seerr; approve the season into the second Sonarr folder from the
      Downloads page. Let both download and import and watch the cards move Searching → Downloading →
      Unpacking → Importing → Adding to Jellyfin → Ready with the pill sliding.
    - Open the film from its poster, its Radarr page and SABnzbd from the pills; open the ready film from
      the home row (it opens in Jellyfin).
    - Prepare a "missing" season of a series that already has episode files: "Remove request" fails with
      the files error and nothing changes. Prepare an "Only in Seerr" title without files: "Remove request"
      removes it; no file is deleted.
    - Snapshot every monitored flag in Radarr/Sonarr at the start; compare at the end: unchanged.
    - Run two library scans and see their chips count up to done.
    - A headless click test covering criteria 1-15 passes on desktop and phone width.
