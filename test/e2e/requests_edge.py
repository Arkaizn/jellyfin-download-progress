"""Request edge cases on the TEST stack (spec: release status, two requesters).

  1. Unreleased: alice requests a film that comes out in 90+ days (picked from Seerr's upcoming list), the admin
     approves it on the plugin -> Waiting for release tab with the expected date, no placeholder.
  2. A second person asks for the same film: Seerr refuses it (409); one card, mine for alice, others for bob.

Usage: python3 -I test/e2e/requests_edge.py
"""
from __future__ import annotations

import sys
import time
from datetime import date, timedelta
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import HttpError, jellyfin_admin, jellyfin_login, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

PLACEHOLDERS = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders"
SHARED = 406956  # Caminandes: Llamigos, no release: stays at Searching


def main() -> int:
    env = load_env()
    jf, s, r = jellyfin_admin(), seerr_admin(), radarr()
    alice_jf = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    bob_jf = jellyfin_login(env["JF_USER2"], env["JF_USER2_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def forget(tmdb: int) -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": tmdb}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    def card(key: str, client=jf) -> dict | None:
        return next((c for c in client.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    def has_placeholder(title: str) -> bool:
        return any((p / ".jdp-placeholder").exists() for p in PLACEHOLDERS.glob(f"*/{title.split(':')[0]}*"))

    # ---- 1. unreleased
    soon = date.today() + timedelta(days=90)
    upcoming = s.get("/api/v1/discover/movies/upcoming", params={"page": 1})["results"]
    film = next(m for m in upcoming if m.get("releaseDate") and date.fromisoformat(m["releaseDate"]) > soon
                and not m.get("mediaInfo"))
    tmdb, title, key = film["id"], film["title"], f"movie:{film['id']}"
    print(f"   unreleased film: {title} ({film['releaseDate']})")
    forget(tmdb)
    seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": tmdb})
    wait_for(lambda: (c := card(key)) and c["Step"] == "PendingApproval" and c, "pending card", timeout=30, interval=0.5)
    res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": key, "Action": "Approve"})
    check(res["Ok"], f"approved on the plugin: {res['Message']}")
    c = wait_for(lambda: (x := card(key)) and x["Step"] not in ("PendingApproval",) and x, "card after approval", timeout=60, interval=1)
    time.sleep(8)  # a placeholder would be written within seconds of approval
    c = card(key)
    check(c["Tab"] == "Waiting" and c["Step"] == "WaitingForRelease", f"on Waiting for release ({c['Tab']}/{c['Step']})")
    # the expected date of a film is its digital (else physical) release, never the cinema date
    check(bool(c.get("CinemaRelease")), f"cinema date known: {c.get('CinemaRelease')}")
    check(not c.get("ExpectedRelease") or c.get("ExpectedReleaseKind") in ("Digital", "Physical", "Estimated"),
          f"expected release is a home release or empty: {c.get('ExpectedRelease')} ({c.get('ExpectedReleaseKind')})")
    check(not has_placeholder(title), "no placeholder for an unreleased film")
    forget(tmdb)

    # ---- 2. a second person asks for the same film
    # Seerr refuses a second open request for a film (409), so one film never has two open requests from
    # different people; the card merge for several requests is covered by the reconciler unit tests.
    forget(SHARED)
    key = f"movie:{SHARED}"
    seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": SHARED})
    try:
        seerr_login(env["JF_USER2"], env["JF_USER2_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": SHARED})
        refused = False
    except HttpError as e:
        refused = e.status == 409
    check(refused, "Seerr refuses bob's second request for the same film")
    c = wait_for(lambda: card(key), "alice's card", timeout=30, interval=0.5)
    check(len([x for x in jf.get("/DownloadProgress/Items?watch=false")["Items"] if x["Key"] == key]) == 1, "one card")
    check(c["Requesters"] == [env["JF_USER1"]], f"admin sees the requester: {c['Requesters']}")
    check(card(key, alice_jf)["Mine"], "alice: under Mine")
    check(not card(key, bob_jf)["Mine"], "bob: under Others")
    check(not card(key, alice_jf).get("Requesters"), "no requester names for a normal user")
    forget(SHARED)

    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
