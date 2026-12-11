"""Alerts live on the TEST stack (spec: Notifications).

  1. The admin sets a generic webhook target (HTTPS, host confirmed first) on the catcher's test-CA certificate.
  2. alice requests Glass Half, whose NZB is broken -> exactly one "needs attention: download failed" webhook
     message, with only the allowed fields and alice's name.
  3. alice keeps Jellyfin Web open; Elephants Dream is requested and downloads -> an in-app "Ready to watch"
     message appears in her session, and a "ready" webhook message goes out, both only after the real item exists.

Usage: python3 -I test/e2e/notifications.py
"""
from __future__ import annotations

import json
import subprocess
import sys
import threading
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import catcher, jellyfin_admin, load_env, qbit, radarr, sab, seerr_admin, seerr_login, wait_for  # noqa: E402

HOOK = "https://catcher:8443/jdp-hook"
FAIL = (420577, "Glass Half")
READY = (9761, "Elephants Dream")
ALLOWED = {"kind", "title", "year", "season", "episodes", "state", "posterUrl", "requestedBy"}


def main() -> int:
    env = load_env()
    jf, s, r, c = jellyfin_admin(), seerr_admin(), radarr(), catcher()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def forget(tmdb: int, title: str) -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": tmdb}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        word = title.split()[0]
        ids = [b["id"] for b in r.get("/api/v3/blocklist", params={"pageSize": 200})["records"] if word in b["sourceTitle"]]
        if ids:
            r.call("DELETE", "/api/v3/blocklist/bulk", body={"ids": ids})
        for mode in ("queue", "history"):
            for slot in sab(mode)[mode]["slots"]:
                if word in slot["filename" if mode == "queue" else "name"]:
                    sab(mode, name="delete", value=slot["nzo_id"], del_files=1)
        q = qbit()
        hs = [t["hash"] for t in q.get("/api/v2/torrents/info") if word in t["name"]]
        if hs:
            q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hs), "deleteFiles": "true"})

    def hooks() -> list[dict]:
        return [json.loads(x["body"]) for x in c.get("/_requests") if x["path"] == "/jdp-hook" and x["method"] == "POST"]

    # ---- 1. webhook target
    res = jf.post("/DownloadProgress/Admin/Settings", {"GenericWebhookConfirmedHost": "catcher", "WebhookIncludeRequesterName": True})
    jf.post("/DownloadProgress/Admin/Secrets/GenericWebhookUrl", {"Value": HOOK})
    settings = jf.get("/DownloadProgress/Admin/Settings")
    check(HOOK not in json.dumps(settings), "the webhook URL is not sent back to the browser")
    for tmdb, title in (FAIL, READY):
        forget(tmdb, title)
    time.sleep(3)
    c.delete("/_requests")

    # ---- 2. failed download -> one admin webhook message
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FAIL[0]})
    s.post(f"/api/v1/request/{req['id']}/approve")
    msg = wait_for(lambda: next((h for h in hooks() if "attention" in h["state"]), None), "failure webhook", timeout=240, interval=2)
    check(msg["state"] == "needs attention: download failed", f"failure message: {msg['state']}")
    check(set(msg) <= ALLOWED, f"only allowed fields: {sorted(msg)}")
    check(msg.get("requestedBy") == [env["JF_USER1"]], f"requester named: {msg.get('requestedBy')}")
    check(msg["posterUrl"] is None or msg["posterUrl"].startswith("https://image.tmdb.org/"), "poster is the public TMDB URL")
    time.sleep(20)
    check(len([h for h in hooks() if "attention" in h["state"]]) == 1, "exactly one failure message")
    forget(*FAIL)

    # ---- 3. ready -> in-app message in alice's open session + webhook
    lines: list[str] = []
    proc = subprocess.Popen([str(ROOT / "scripts" / "browser.sh"), "watch_messages.mjs", "300"],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    threading.Thread(target=lambda: [lines.append(x.strip()) for x in proc.stdout], daemon=True).start()
    wait_for(lambda: "READY" in lines, "alice's browser session", timeout=120, interval=1)
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": READY[0]})
    s.post(f"/api/v1/request/{req['id']}/approve")
    t0 = time.time()
    ready = wait_for(lambda: next((h for h in hooks() if h["state"] == "ready to watch"), None), "ready webhook", timeout=300, interval=1)
    check(ready["title"] == READY[1], f"ready message for {ready['title']} after {time.time() - t0:.0f} s")
    card = next(x for x in jf.get("/DownloadProgress/Items?watch=false")["Items"] if x["Key"] == f"movie:{READY[0]}")
    check(card["Step"] == "Ready" and card.get("ItemId"), "the card is Ready with the real item")
    shown = wait_for(lambda: next((json.loads(x) for x in lines if x.startswith("{") and READY[1] in x and "ready to watch" in x), None),
                     "in-app message", timeout=30, interval=1)
    check(f"{READY[1]}" in shown["text"], f"in-app message shown to alice: {shown['text']!r}")
    check(not shown["html"], "the message is plain text")
    proc.kill()
    forget(*READY)

    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
