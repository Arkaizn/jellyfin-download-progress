"""Admin actions through the plugin, live on the TEST stack (spec: needs-attention buttons, blocklist + search,
pause/resume, remove, mark as waiting).

Agent 327 has two releases in the fake indexer: a 1080p NZB (preferred) and a 720p torrent.
  1. request + approve -> Radarr grabs the NZB (slow) -> Pause / Resume in SABnzbd
  2. Blocklist + search again -> the NZB lands on Radarr's blocklist, Radarr grabs the torrent
  3. Pause / Resume in qBittorrent (5.x: stop/start)
  4. Mark waiting is refused while a download runs; Remove deletes it from Radarr and qBittorrent
  5. Mark waiting 20 days -> Waiting tab with a retry date, placeholder gone

Usage: python3 -I test/e2e/admin_actions.py
"""
from __future__ import annotations

import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import JELLYFIN, Client, jellyfin_admin, load_env, qbit, radarr, sab, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB, TITLE = 457784, "Agent 327"
KEY = f"movie:{TMDB}"
PLACEHOLDERS = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders" / "movies"


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    s, r, q = seerr_admin(), radarr(), qbit()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def card() -> dict | None:
        return next((c for c in jf.get("/DownloadProgress/Items")["Items"] if c["Key"] == KEY), None)

    def act(action: str, **extra) -> dict:
        res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": KEY, "Action": action, **extra})
        print(f"     {action}: {res['Ok']} {res['Message']}", flush=True)
        return res

    def queue() -> list[dict]:
        return [x for x in r.get("/api/v3/queue", params={"includeMovie": "true"})["records"] if (x.get("movie") or {}).get("tmdbId") == TMDB]

    # Clean slate: no film, no request, no blocklist entry, no leftover downloads.
    for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
    media = (s.get(f"/api/v1/movie/{TMDB}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")
    blocked = [b["id"] for b in r.get("/api/v3/blocklist", params={"pageSize": 200})["records"] if "Agent.327" in b["sourceTitle"]]
    if blocked:
        r.delete("/api/v3/blocklist/bulk", body={"ids": blocked})
    hashes = [t["hash"] for t in q.get("/api/v2/torrents/info") if t["name"].startswith("Agent.327")]
    if hashes:
        q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hashes), "deleteFiles": "true"})
    sab("config", name="speedlimit", value="100K")
    q.post_form("/api/v2/transfer/setDownloadLimit", {"limit": str(100 * 1024)})

    # a card left by an aborted run still holds the old request id: let the plugin drop it first
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    Client(JELLYFIN, {"Authorization": f"Bearer {secret}"}).post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})
    wait_for(lambda: card() is None, "old card gone", timeout=60, interval=0.5)

    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    wait_for(card, "card", timeout=30, interval=0.3)
    act("Approve")
    c = wait_for(lambda: (lambda c: c if c and c["Step"] == "Downloading" and c.get("Downloads") else None)(card()),
                 "downloading", timeout=120, interval=0.5)
    check(c["Downloads"][0]["Client"] == "SABnzbd", f"first grab is the NZB ({c['Downloads'][0]['Release']})")

    # 1. SABnzbd pause / resume
    check(act("Pause")["Ok"], "pause accepted")
    wait_for(lambda: card()["Step"] == "Paused" or None, "card shows Paused", timeout=10, interval=0.3)
    slots = sab("queue")["queue"]["slots"]
    check(any(x["filename"].startswith("Agent.327") and x["status"] == "Paused" for x in slots), "job paused in SABnzbd")
    check(act("Resume")["Ok"], "resume accepted")
    wait_for(lambda: card()["Step"] == "Downloading" or None, "card shows Downloading again", timeout=10, interval=0.3)

    # 2. Blocklist + search again
    check(act("BlocklistAndSearch")["Ok"], "blocklist + search accepted")
    wait_for(lambda: any("Agent.327.Operation.Barbershop.2017.1080p" in b["sourceTitle"]
                         for b in r.get("/api/v3/blocklist", params={"pageSize": 200})["records"]) or None,
             "NZB on Radarr's blocklist", timeout=30, interval=1)
    check(True, "NZB on Radarr's blocklist")
    check(not any(x["filename"].startswith("Agent.327") for x in sab("queue")["queue"]["slots"]), "NZB job gone from SABnzbd")
    c = wait_for(lambda: (lambda c: c if c and c.get("Downloads") and c["Downloads"][0]["Client"] == "qBittorrent" else None)(card()),
                 "torrent grabbed instead", timeout=120, interval=1)
    check(True, f"search again grabbed the torrent ({c['Downloads'][0]['Release']})")

    # 3. qBittorrent pause / resume
    check(act("Pause")["Ok"], "pause accepted (qBittorrent)")
    wait_for(lambda: any(t["name"].startswith("Agent.327") and t["state"] in ("stoppedDL", "pausedDL")
                         for t in q.get("/api/v2/torrents/info")) or None, "torrent stopped", timeout=10, interval=0.3)
    check(True, "torrent stopped in qBittorrent")
    wait_for(lambda: card()["Step"] == "Paused" or None, "card shows Paused (torrent)", timeout=10, interval=0.3)
    check(act("Resume")["Ok"], "resume accepted (qBittorrent)")
    wait_for(lambda: any(t["name"].startswith("Agent.327") and t["state"] not in ("stoppedDL", "pausedDL")
                         for t in q.get("/api/v2/torrents/info")) or None, "torrent running again", timeout=10, interval=0.3)
    check(True, "torrent running again")

    # 4. waiting refused while downloading, then remove
    check(not act("MarkWaiting", Days=20)["Ok"], "mark waiting refused while a download runs")
    check(act("Remove")["Ok"], "remove accepted")
    wait_for(lambda: not queue() or None, "queue empty", timeout=30, interval=1)
    check(not any(t["name"].startswith("Agent.327") for t in q.get("/api/v2/torrents/info")), "torrent gone from qBittorrent")
    wait_for(lambda: not (card() or {}).get("Downloads") or None, "card without download", timeout=30, interval=0.5)

    # 5. mark waiting
    check(act("MarkWaiting", Days=20)["Ok"], "mark waiting 20 days accepted")
    c = wait_for(lambda: (lambda c: c if c and c["Tab"] == "Waiting" else None)(card()), "card in Waiting tab", timeout=30, interval=0.5)
    check(bool(c.get("RetryAt")), f"retry date shown ({c.get('RetryAt')})")
    wait_for(lambda: not any(PLACEHOLDERS.glob("Agent 327*")) or None, "placeholder removed", timeout=30, interval=0.5)
    check(True, "placeholder removed for the waiting title")

    sab("config", name="speedlimit", value="2M")
    q.post_form("/api/v2/transfer/setDownloadLimit", {"limit": "0"})
    time.sleep(0.1)
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
