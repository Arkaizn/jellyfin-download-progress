# Latency

Measured on the Docker test stack (`test/stack`, Jellyfin 12.4, SABnzbd, Radarr, Seerr on one machine) with
`python3 -I test/e2e/latency.py`, 10 samples each. The spec asks for these numbers on the reference setup; they
were measured on the test stack instead, as agreed. Run the probe again on the real server once the plugin is
installed there.

| What | Spec | Median | Range |
|---|---|---|---|
| SABnzbd progress → bar on the Downloads page (headless browser) | within 2 s | **1.2 s** | 0.6 – 1.6 s |
| Seerr approval → card leaves "pending approval" (plugin response) | within 5 s | **0.4 s** | 0.3 – 0.6 s |

## How it is measured

- **Progress.** A Tears of Steel download runs in SABnzbd at 400 KB/s. The probe reads SABnzbd's own
  percentage every 0.1 s, and a headless browser signed in as a normal user reads the bar's width on the
  Downloads page every 50 ms. A sample is the time from SABnzbd reporting a new percentage to the bar
  showing it. Both run on the same machine and clock.
- **Steps.** A normal user requests an unreleased film in Seerr (so nothing downloads). The admin approves
  it through Seerr's API; the sample is the time from that call returning to the plugin's response showing the
  new step. Seerr's webhook triggers the re-check, so this does not wait for a poll. The page shows it at its next
  poll, at most 1 s later while someone watches.

## Why it is this fast, and quiet otherwise

- While anyone has a progress view open, the plugin reads SABnzbd and qBittorrent once a second, shared by all
  viewers, and the page polls the plugin once a second with an ETag (a 304 when nothing changed).
- Step changes come from the webhooks of Seerr, Radarr and Sonarr, which only make the plugin re-read the real
  state at once.
- Downloads in other clients follow the Radarr/Sonarr queue, which those apps refresh about once a minute.
  Such cards say "updates about every minute".
- With no view open and nothing downloading, the plugin sends no requests to the download clients, and reads
  Seerr and the arr apps only once every 30 minutes, to notice refused imports and deleted requests that send
  no webhook (`test/e2e/idle_requests.py` counts requests through the admin diagnostics endpoint).
