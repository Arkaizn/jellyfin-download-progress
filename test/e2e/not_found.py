"""Not found on the TEST stack (spec 002: a title searched longer than NotFoundAfterDays stays on Active, in the
"Not found" section).

  1. Film: alice requests Caminandes: Llamigos (no release on the fake indexer), the admin approves it. Its
     Radarr "added" date is moved 40 days back in the test Radarr's database, so it counts as searched for
     40 days: the card shows "Not found" on Active, without a placeholder or poster bar.
  2. "Keep waiting 6 months" moves it to Waiting with a retry date about 180 days ahead; "Search again" brings it
     back to Not found.
  3. "Remove request": nothing is downloaded, so the Seerr request and the Radarr entry are deleted (no file, no
     monitoring change), the card goes, and the film can be requested again.
  4. Season: Pioneer One season 1 on Not found. Its series has episode files, so "Remove request" fails with the
     files error and changes nothing in Sonarr or Seerr.

Only for the throwaway test stack: it writes to the test Radarr's and Sonarr's databases.
Usage: python3 -I test/e2e/not_found.py
"""
from __future__ import annotations

import base64
import json
import sqlite3
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, jellyfin_login, load_env, radarr, seerr_admin, seerr_login, sonarr, wait_for  # noqa: E402

DATA = Path(__file__).resolve().parents[1] / "stack" / "data"
FILM = 406956  # Caminandes: Llamigos, no release on the fake indexer
SHOW_TVDB = 170551  # Pioneer One


def backdate(app: str, table: str, row_id: int, days: int) -> str:
    """Moves the "added" date of a test Radarr movie or Sonarr series back; returns the old value."""
    db = sqlite3.connect(DATA / app / f"{app}.db")
    try:
        old = db.execute(f"select Added from {table} where Id=?", (row_id,)).fetchone()[0]
        when = (datetime.now(timezone.utc) - timedelta(days=days)).strftime("%Y-%m-%d %H:%M:%SZ")
        db.execute(f"update {table} set Added=? where Id=?", (when, row_id))
        db.commit()
        return old
    finally:
        db.close()


def restore_added(app: str, table: str, row_id: int, value: str) -> None:
    db = sqlite3.connect(DATA / app / f"{app}.db")
    try:
        db.execute(f"update {table} set Added=? where Id=?", (value, row_id))
        db.commit()
    finally:
        db.close()


def main() -> int:
    env = load_env()
    jf, s, r, so = jellyfin_admin(), seerr_admin(), radarr(), sonarr()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    alice_jf = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    hook = Client(JELLYFIN, {"Authorization": f"Bearer {secret}"})
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def read_now() -> None:
        hook.post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})

    def card(key: str, client=jf) -> dict | None:
        return next((c for c in client.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    def on_tab(key: str, tab: str, timeout: float = 60) -> dict:
        read_now()
        return wait_for(lambda: (c := card(key)) and c["Tab"] == tab and c, f"{key} on {tab}", timeout=timeout, interval=1)

    def not_found(key: str, timeout: float = 60) -> dict:
        read_now()
        return wait_for(lambda: (c := card(key)) and c["Tab"] == "Active" and c.get("Attention") == "NoReleaseFound" and c,
                        f"{key} not found", timeout=timeout, interval=1)

    def act(key: str, action: str, days: int | None = None) -> dict:
        body = {"Key": key, "Action": action} | ({"Days": days} if days is not None else {})
        return jf.post("/DownloadProgress/Admin/Items/Action", body)

    # ---- 1. film on Not found
    key = f"movie:{FILM}"
    media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")
    for m in r.get("/api/v3/movie", params={"tmdbId": FILM}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
    alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FILM})
    read_now()
    wait_for(lambda: (c := card(key)) and c["Step"] == "PendingApproval", "pending film", timeout=30)
    check(act(key, "Approve")["Ok"], "film approved")
    movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film in Radarr", timeout=60)
    backdate("radarr", "Movies", movie["id"], 40)
    c = not_found(key)
    check(c.get("SearchingSince") is not None, f"film Not found on Active, searching since {c.get('SearchingSince')}")
    check(not c.get("BarItemIds"), "no poster bar for a Not found card")
    rc = subprocess.run(["scripts/browser.sh", "not_found_tab.mjs", c["Title"]], cwd=Path(__file__).resolve().parents[2], check=False).returncode
    check(rc == 0, "browser: Not found section, card and its actions")
    mine = card(key, alice_jf)
    check(mine is not None and mine["Tab"] == "Active" and mine.get("Attention") == "NoReleaseFound" and not mine.get("AttentionDetail"),
          "alice sees her card as Not found")
    count = alice_jf.get("/DownloadProgress/Count")["Mine"]
    expected = sum(1 for c in alice_jf.get("/DownloadProgress/Items?watch=false")["Items"]
                   if c["Mine"] and c["Tab"] == "Active" and c.get("Attention") != "NoReleaseFound")
    check(count == expected, f"the badge leaves Not found out ({count} = {expected})")

    # ---- 2. keep waiting, then search again
    res = act(key, "MarkWaiting", 180)
    check(res["Ok"], f"keep waiting 6 months: {res['Message']}")
    c = on_tab(key, "Waiting")
    retry = datetime.fromisoformat(c["RetryAt"])
    check(abs((retry - datetime.now(timezone.utc)).days - 180) <= 1, f"retry date about 180 days ahead: {c['RetryAt']}")
    check(act(key, "SearchAgain")["Ok"], "search again")
    not_found(key)
    check(True, "back on Not found after the search found nothing")

    # ---- 3. remove request: nothing downloaded, so the Seerr request and the Radarr entry go
    res = act(key, "RemoveRequest")
    check(res["Ok"] and "no files deleted" in res["Message"], f"remove request: {res['Message']}")
    read_now()
    wait_for(lambda: card(key) is None, "film card gone", timeout=60)
    check(True, "film card gone")
    check(not r.get("/api/v3/movie", params={"tmdbId": FILM}), "Radarr entry deleted (it had no file)")
    left = [x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"] if x["media"]["tmdbId"] == FILM]
    check(not left, "Seerr request deleted")
    info = s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}
    print(f"   Seerr media status after the delete: {info.get('status')}")
    again = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FILM})
    check(bool(again.get("id")), "the film can be requested again")
    s.delete(f"/api/v1/request/{again['id']}")
    media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")

    # ---- 4. season
    series = next(x for x in so.get("/api/v3/series") if x["tvdbId"] == SHOW_TVDB)
    skey = f"tv:{SHOW_TVDB}:s1"
    request = next((x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"]
                    if x["type"] == "tv" and x["media"].get("tvdbId") == SHOW_TVDB), None)
    if request is None:
        print("FAIL Pioneer One has no Seerr request: the test stack is not in its usual state")
        return 1
    old_added = backdate("sonarr", "Series", series["id"], 50)
    try:
        before = so.get(f"/api/v3/series/{series['id']}")
        eps_before = [(e["id"], e["monitored"]) for e in so.get("/api/v3/episode", params={"seriesId": series["id"]})]
        files_before = len(so.get("/api/v3/episodefile", params={"seriesId": series["id"]}))
        not_found(skey)
        check(True, "season Not found on Active")
        res = act(skey, "RemoveRequest")
        check(not res["Ok"] and res["Message"] == "Can't delete, there are already downloaded files.", f"remove season request: {res['Message']}")
        after = so.get(f"/api/v3/series/{series['id']}")
        check([(x["seasonNumber"], x["monitored"]) for x in after["seasons"]] == [(x["seasonNumber"], x["monitored"]) for x in before["seasons"]]
              and after["monitored"] == before["monitored"], "Sonarr: series and seasons unchanged")
        check([(e["id"], e["monitored"]) for e in so.get("/api/v3/episode", params={"seriesId": series["id"]})] == eps_before, "episodes unchanged")
        check(len(so.get("/api/v3/episodefile", params={"seriesId": series["id"]})) == files_before, "episode files kept")
        still = [x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"] if x["id"] == request["id"]]
        check(bool(still), "Seerr request kept")
        check(card(skey) is not None, "season card stays")
    finally:
        restore_added("sonarr", "Series", series["id"], old_added)
        read_now()

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
