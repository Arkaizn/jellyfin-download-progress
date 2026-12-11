# Security

This plugin connects Jellyfin to Seerr, Radarr, Sonarr, SABnzbd and qBittorrent, and can send alerts out of the
setup. This page describes what it protects, how, and what it deliberately sends out.

## Reporting a problem

Please report security issues privately through GitHub's **private vulnerability reporting** on this repository
(*Security › Report a vulnerability*), not in a public issue. Include the plugin version, the Jellyfin version and
the steps to reproduce. You get a first answer within two weeks. This is a hobby project without a bounty; fixes go into the next version.

## What it protects

**Secrets stay on the server.**
- The API keys of Seerr, Radarr, Sonarr and SABnzbd, the qBittorrent password, the webhook URLs, the inbound
  webhook secret, the web push (VAPID) private key and the placeholder marker key are stored in
  `plugins/configurations/DownloadProgress/secrets.json`. The file is readable only by the Jellyfin user.
  It is not in the plugin's XML configuration, which Jellyfin hands to admins.
- These secrets are **write-only** in the settings: once saved, the page shows "set" and never gets the value
  back, not even for admins.
- They never appear in an API response, the injected scripts, the HTML or the browser's network traffic.
  `test/e2e/har_scan.py` checks this. It records a full admin and user session and searches it, together with
  the Jellyfin logs, for every secret, in plain, URL-encoded and base64 form.
- The one exception is the **inbound webhook secret**. Admins (only) see it in the settings, because they copy it
  into Seerr, Radarr and Sonarr. It can be regenerated at any time.

**No secrets in logs.** SABnzbd takes its key in the URL, so the plugin never logs request URLs, headers or
bodies of calls to other services. Its HTTP clients have Jellyfin's request logging removed. Errors are logged
with the service name and status only.

**No open proxy (SSRF).** The browser can call only the plugin's fixed endpoints. None of them takes a URL, host
or path. The plugin calls only the service URLs an admin saved, followed by fixed API paths.

**Authorization is checked on the server.**
- Every endpoint needs a signed-in Jellyfin user, and admin actions and settings use Jellyfin's
  administrator policy. Two exceptions carry no data: the inbound webhook endpoint, which needs the webhook
  secret instead, and the web push service worker script (`sw.js`), which is static.
- For other users, the server removes requester names, release names, file paths, indexer and client details
  before sending. They are not just hidden in the page.
- `test/e2e/api_auth.py` calls the user and admin endpoints as an anonymous caller and as a normal user, and
  checks the refusals.

**Inbound webhooks** from Seerr, Radarr and Sonarr need the shared secret: HTTP basic auth (Radarr/Sonarr) or a
bearer header (Seerr), compared in constant time. Calls without it, or with a wrong one, are rejected and have no
effect. A valid call also changes nothing by itself: the plugin reads only IDs from it and then re-reads the real
state through the APIs.

**Safe rendering.** Titles, release names and messages from other services are untrusted text. The web client
sets them as text, never as HTML. A test fails if `innerHTML` is used with data. In-app messages are sent as plain
text with `<`, `>`, `&` and `"` replaced.

**Placeholders.** Each placeholder folder carries a marker with an HMAC of its path, made with a per-install
key. The plugin deletes only folders whose marker verifies, and only the files it wrote itself. A folder with any
other file is left alone and reported to admins. The placeholder folder is checked so that it never lies inside
a media folder, and no media folder lies inside it.

## What leaves the setup, on purpose

**Discord and other webhooks** (only if an admin sets one):
- Only admins can set or change a target. The URL is treated as a secret: write-only, never logged.
- Targets must use HTTPS. Discord URLs must have the shape of a Discord webhook URL. Any other host needs the
  admin to confirm that host by name. Redirects are not followed.
- A message contains the title, year, state ("ready", "needs attention: import failed", "waiting for
  approval"), the public TMDB poster URL and the **requester's name**. It never contains API keys, server or
  service addresses, links to the Jellyfin server, file paths, release names or indexer names.
- **The requester's name** is personal data about another user of the server. It is stored on Discord's (or the
  other target's) servers, with what that person requested, and anyone in the channel can read it. It is on by
  default; the settings switch next to the risk text turns it off.
- If the URL leaks, others can post into that channel: replace the webhook in Discord and save the new URL.
- If the target is down or rate-limits, the plugin retries a few times and then drops the alert. It logs this
  without the URL.

**Web push** (only for users who turn it on):
- The VAPID key pair is generated on the server; the private key never leaves it.
- Payloads are encrypted for the browser (RFC 8291). They carry only the title, the state and a link path to the
  Jellyfin item.
- The plugin sends pushes only to the known push services of Google, Mozilla, Apple and Microsoft, over HTTPS.
- No contact address is sent. Only Apple, which refuses pushes without one, gets the neutral placeholder
  `mailto:webpush@example.com`.

**Posters.** Placeholders get their cover from TMDB's public image server, so the Jellyfin server fetches
those images from the internet.
