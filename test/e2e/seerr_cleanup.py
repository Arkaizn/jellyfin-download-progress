"""Seerr clean-up on the TEST stack (spec: Downloads page, Requested tab, "Not searching" group).

  1. Setting off: a film deleted in Radarr keeps its Seerr request.
  2. Setting on: a film deleted in Radarr loses its Seerr request and Seerr's media data, and only that film.
  3. "Remove all requests" on the Requested tab deletes the requests of the "Not searching" titles, Seerr only.
Radarr deletes keep files (the test films have none). Afterwards the setting is off again and both films are gone
from Seerr and Radarr.

Only for the throwaway test stack. Usage: python3 -I test/e2e/seerr_cleanup.py
"""
from __future__ import annotations

import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

DRAMA = 253777  # Caminandes: Llama Drama
DILLAMA = 253774  # Caminandes: Gran Dillama


def main() -> int:
    env = load_env()
    jf, s, r = jellyfin_admin(), seerr_admin(), radarr()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    hook = Client(JELLYFIN, {"Authorization": f"Bearer {secret}"})
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def read_now() -> None:
        hook.post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})

    def requests_for(tmdb: int) -> list[dict]:
        return [x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"]
                if x["type"] == "movie" and x["media"].get("tmdbId") == tmdb]

    def media_id(tmdb: int):
        return (s.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("id")

    def in_radarr(tmdb: int) -> list[dict]:
        return r.get("/api/v3/movie", params={"tmdbId": tmdb})

    def clean(tmdb: int) -> None:
        for x in requests_for(tmdb):
            s.delete(f"/api/v1/request/{x['id']}")
        if media_id(tmdb):
            s.delete(f"/api/v1/media/{media_id(tmdb)}")
        for m in in_radarr(tmdb):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})

    def card(key: str) -> dict | None:
        return next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    def setting(on: bool) -> None:
        jf.post("/DownloadProgress/Admin/Settings", {"DeleteSeerrRequestOnArrDelete": on})

    check(jf.get("/DownloadProgress/Admin/Settings").get("DeleteSeerrRequestOnArrDelete") is False, "setting is off by default")
    for tmdb in (DRAMA, DILLAMA):
        clean(tmdb)
    try:
        for tmdb in (DRAMA, DILLAMA):
            req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": tmdb})
            s.post(f"/api/v1/request/{req['id']}/approve")
        for tmdb in (DRAMA, DILLAMA):
            wait_for(lambda: in_radarr(tmdb), f"film {tmdb} in Radarr", timeout=90)
        # the plugin must have seen both films in Radarr before they are deleted
        for _ in range(3):
            read_now()
            time.sleep(12)
        check(card(f"movie:{DRAMA}") is not None and card(f"movie:{DILLAMA}") is not None, "both cards shown")

        # ---- 1. setting off: the delete leaves the request alone
        r.delete(f"/api/v3/movie/{in_radarr(DRAMA)[0]['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
        time.sleep(45)
        check(len(requests_for(DRAMA)) == 1, "setting off: request kept after the delete in Radarr")

        # ---- 2. setting on: only the deleted film loses its request
        setting(True)
        read_now()
        time.sleep(15)
        r.delete(f"/api/v3/movie/{in_radarr(DILLAMA)[0]['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
        gone = wait_for(lambda: not requests_for(DILLAMA) or None, "Gran Dillama request deleted", timeout=120, interval=5)
        check(gone is not None, "setting on: request of the deleted film deleted")
        check(wait_for(lambda: media_id(DILLAMA) is None or None, "media data cleared", timeout=30) is not None, "setting on: Seerr media data of the film cleared")
        check(len(requests_for(DRAMA)) == 1, "setting on: the film deleted earlier (setting off) keeps its request")
        read_now()
        check(wait_for(lambda: card(f"movie:{DILLAMA}") is None or None, "Gran Dillama card gone", timeout=60) is not None, "card of the deleted film gone")
        setting(False)

        # ---- 3. "Remove all requests" takes the remaining Not searching film (after the plugin's 10-minute wait)
        c = wait_for(lambda: (read_now(), x := card(f"movie:{DRAMA}")) and x.get("Attention") == "NotInArr" and x, "Llama Drama not searching", timeout=720, interval=10)
        check(c["Tab"] == "Requested", "not searching card on Requested")
        res = jf.post("/DownloadProgress/Admin/Items/Bulk", {"Action": "RemoveRequest", "Tab": "Requested"})
        print("   ", res["Message"])
        check(res["Ok"], "Remove all requests ran")
        check(not requests_for(DRAMA), "its request deleted")
        check(media_id(DRAMA) is None, "its Seerr media data cleared")
        check(not in_radarr(DRAMA), "Radarr untouched (still without the film)")
        read_now()
        check(wait_for(lambda: card(f"movie:{DRAMA}") is None or None, "card gone", timeout=60) is not None, "its card gone")
    finally:
        setting(False)
        for tmdb in (DRAMA, DILLAMA):
            clean(tmdb)
        read_now()

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
