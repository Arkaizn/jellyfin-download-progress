"""Approve a season into the second Sonarr folder, and "Add to Sonarr", on the TEST stack (spec 002, criterion 8;
decisions 39-43). Uses Breaking Bad (TMDB 1396), which the test indexers have no release for.

  1. alice requests season 1 and, separately, season 2. The Targets endpoint offers /media/shows and
     /media/anime-shows and every profile; Approve season 1 into /media/anime-shows with the profile HD-1080p:
     Sonarr gets the series in that folder with that profile. Season 2 is approved with the plain confirm.
  2. The series is deleted in Sonarr (no files). After the plugin's 10-minute wait both seasons show "Only in
     Seerr". "Add to Sonarr" on season 1 into /media/shows with the profile HD-720p: the series is back in
     Sonarr there; season 2 (also only in Seerr) goes along: alice gets one new approved Seerr request for
     seasons 1 and 2, and Sonarr monitors both seasons.
  3. Clean up: series deleted in Sonarr (no files), requests and media data deleted in Seerr.

Only for the throwaway test stack. Usage: python3 -I test/e2e/approve_folder.py
"""
from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, load_env, seerr_admin, seerr_login, sonarr, wait_for  # noqa: E402

TMDB, TVDB = 1396, 81189


def main() -> int:
    env = load_env()
    jf, s, so = jellyfin_admin(), seerr_admin(), sonarr()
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

    def card(key: str) -> dict | None:
        return next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    def act(key: str, action: str, **extra) -> dict:
        return jf.post("/DownloadProgress/Admin/Items/Action", {"Key": key, "Action": action, **extra})

    def requests() -> list[dict]:
        return [x for x in s.get("/api/v1/request", params={"take": 200, "filter": "all"})["results"] if x["media"].get("tmdbId") == TMDB]

    def series() -> dict | None:
        return next((x for x in so.get("/api/v3/series") if x["tvdbId"] == TVDB), None)

    def forget() -> None:
        if (x := series()) is not None:
            so.delete(f"/api/v3/series/{x['id']}", params={"deleteFiles": "false", "addImportListExclusion": "false"})
        for r in requests():
            s.delete(f"/api/v1/request/{r['id']}")
        media = (s.get(f"/api/v1/tv/{TMDB}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    forget()
    s1, s2 = f"tv:{TVDB}:s1", f"tv:{TVDB}:s2"
    try:
        # ---- 1. approve season 1 into the second folder with a picked profile
        r1 = alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": TMDB, "seasons": [1]})
        r2 = alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": TMDB, "seasons": [2]})
        check(r1.get("status") == 1 and r2.get("status") == 1, "two pending requests, one per season")
        read_now()
        wait_for(lambda: (c := card(s1)) and c["Step"] == "PendingApproval" and card(s2), "two pending season cards", timeout=60, interval=2)
        t = jf.get("/DownloadProgress/Admin/Items/Targets", params={"key": s1})
        profiles = {p["Name"]: p["Id"] for p in t["Profiles"]}
        check([f["Path"] for f in t["Folders"]] == ["/media/shows", "/media/anime-shows"], f"Sonarr folders: {[f['Path'] for f in t['Folders']]}")
        check(next(f for f in t["Folders"] if f["Suggested"])["Path"] == "/media/shows", "not anime: /media/shows suggested")
        res = act(s1, "Approve", RootFolder="/media/anime-shows", ProfileId=profiles["HD-1080p"])
        check(res["Ok"], f"approve season 1: {res['Message']}")
        x = wait_for(series, "series in Sonarr", timeout=90, interval=2)
        check(x["rootFolderPath"].rstrip("/") == "/media/anime-shows", f"Sonarr folder: {x['rootFolderPath']}")
        check(x["qualityProfileId"] == profiles["HD-1080p"], f"Sonarr profile {x['qualityProfileId']} = HD-1080p")
        check(act(s2, "Approve")["Ok"], "approve season 2 (plain)")

        # ---- 2. series gone from Sonarr: Only in Seerr, then Add to Sonarr
        wait_for(lambda: s.get(f"/api/v1/request/{r2['id']}")["status"] == 2 or None, "season 2 approved", timeout=30)
        x = series()
        so.delete(f"/api/v3/series/{x['id']}", params={"deleteFiles": "false", "addImportListExclusion": "false"})
        for key in (s1, s2):
            c = wait_for(lambda: (read_now(), y := card(key)) and y.get("Attention") == "NotInArr" and y, f"{key} Only in Seerr", timeout=900, interval=10)
            check(c["Tab"] == "Requested", f"{key}: Only in Seerr on Requested")
        res = act(s1, "AddToArr", RootFolder="/media/shows", ProfileId=profiles["HD-720p"])
        check(res["Ok"], f"add season 1 to Sonarr: {res['Message']}")
        x = wait_for(series, "series back in Sonarr", timeout=90, interval=2)
        check(x["rootFolderPath"].rstrip("/") == "/media/shows" and x["qualityProfileId"] == profiles["HD-720p"],
              f"back in {x['rootFolderPath']} with profile {x['qualityProfileId']}")
        now = requests()
        check(len(now) == 1 and [q["seasonNumber"] for q in now[0]["seasons"]] == [1, 2] and now[0]["status"] == 2
              and now[0]["requestedBy"]["id"] == r1["requestedBy"]["id"] and now[0]["id"] not in (r1["id"], r2["id"]),
              f"alice's two lost seasons: one new approved request for seasons 1 and 2: {[(r['id'], r['status'], [q['seasonNumber'] for q in r['seasons']]) for r in now]}")
        x = wait_for(lambda: (y := series()) and {q["seasonNumber"]: q["monitored"] for q in y["seasons"]}.get(2) and y, "season 2 monitored by Seerr", timeout=60, interval=2)
        monitored = {q["seasonNumber"]: q["monitored"] for q in x["seasons"]}
        check(bool(monitored.get(1) and monitored.get(2)), f"Sonarr monitors seasons 1 and 2 as Seerr sent them: {monitored}")
        read_now()
        c = wait_for(lambda: (read_now(), y := card(s2)) and y.get("Attention") != "NotInArr" and y, "season 2 card updated", timeout=60, interval=3)
        check(c.get("Attention") != "NotMonitored", f"season 2 card is not stuck as not monitored: {c['Step']} {c.get('Attention')}")
    finally:
        forget()
        read_now()

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
