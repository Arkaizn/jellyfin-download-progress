"""0.4 removal, approve and monitoring rules on the TEST stack (spec 002, criteria 7 and 8).

  0. Snapshot of every monitored flag in the test Radarr and Sonarr (films, series, seasons, episodes).
  1. "Remove request" on Pioneer One season 1 (the series has episode files): the answer is the files error, the
     Seerr request and the Sonarr series stay.
  2. Caminandes: Llamigos (no release exists) is requested and pending: the Targets endpoint offers the folders
     and every profile; "Approve" with the folder /media/anime-movies and the profile HD-1080p (not the default)
     lands in Radarr in that folder with that profile; an unknown folder or profile is refused.
  3. "Remove request" on that film (nothing downloaded): the Seerr request and the Radarr entry go, no file.
  4. With --slow: the film is requested and approved again, deleted in Radarr, and after the 10 minutes the
     plugin waits it shows "Only in Seerr"; "Add to Radarr" brings it back into Radarr in the chosen folder,
     with a new Seerr request that is still alice's (Seerr cannot re-send an approved one).
  5. The monitored flags of everything that existed before are unchanged.

Only for the throwaway test stack. Usage: python3 -I test/e2e/remove_rules.py [--slow]
"""
from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, sonarr, wait_for  # noqa: E402

SHOW_TVDB = 170551  # Pioneer One: season 1 has episode files
FILM = 406956  # Caminandes: Llamigos: no release on the test indexers
FILES_ERROR = "Can't delete, there are already downloaded files."


def snapshot(r: Client, so: Client) -> dict[str, bool]:
    flags: dict[str, bool] = {}
    for m in r.get("/api/v3/movie"):
        flags[f"movie:{m['id']}"] = m["monitored"]
    for s in so.get("/api/v3/series"):
        flags[f"series:{s['id']}"] = s["monitored"]
        for season in s["seasons"]:
            flags[f"season:{s['id']}:{season['seasonNumber']}"] = season["monitored"]
        for e in so.get("/api/v3/episode", params={"seriesId": s["id"]}):
            flags[f"episode:{e['id']}"] = e["monitored"]
    return flags


def files(r: Client, so: Client) -> set[str]:
    out = {f"moviefile:{f['id']}" for m in r.get("/api/v3/movie") for f in ([m["movieFile"]] if m.get("movieFile") else [])}
    for s in so.get("/api/v3/series"):
        out |= {f"episodefile:{f['id']}" for f in so.get("/api/v3/episodefile", params={"seriesId": s["id"]})}
    return out


def main() -> int:
    slow = "--slow" in sys.argv
    env = load_env()
    jf, s, r, so = jellyfin_admin(), seerr_admin(), radarr(), sonarr()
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

    def seerr_requests(pred) -> list[dict]:
        return [x for x in s.get("/api/v1/request", params={"take": 200, "filter": "all"})["results"] if pred(x)]

    def forget_film() -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": FILM}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    def request_film() -> dict:
        req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FILM})
        read_now()
        return req

    forget_film()
    before = snapshot(r, so)
    files_before = files(r, so)
    print(f"snapshot: {len(before)} monitored flags, {len(files_before)} files")

    # ---- 1. files: nothing changes
    skey = f"tv:{SHOW_TVDB}:s1"
    c = wait_for(lambda: (read_now(), card(skey))[1], "Pioneer One season 1 card", timeout=60, interval=3)
    series = next(x for x in so.get("/api/v3/series") if x["tvdbId"] == SHOW_TVDB)
    reqs = seerr_requests(lambda x: x["type"] == "tv" and x["media"].get("tvdbId") == SHOW_TVDB)
    res = act(skey, "RemoveRequest")
    check(not res["Ok"] and res["Message"] == FILES_ERROR, f"season with files: {res['Message']}")
    check(any(x["id"] == series["id"] for x in so.get("/api/v3/series")), "Sonarr series still there")
    check(len(seerr_requests(lambda x: x["type"] == "tv" and x["media"].get("tvdbId") == SHOW_TVDB)) == len(reqs), "Seerr requests still there")
    res = act(skey, "SearchAgain")
    check(res["Ok"], f"search again: {res['Message']}")

    # ---- 2. approve into a chosen folder
    key = f"movie:{FILM}"
    req = request_film()
    c = wait_for(lambda: (read_now(), x := card(key)) and x["Step"] == "PendingApproval" and x, "pending card", timeout=60, interval=2)
    offered = jf.get("/DownloadProgress/Admin/Items/Targets", params={"key": key})
    targets = offered["Folders"]
    paths = [f["Path"] for f in targets]
    profiles = {p["Name"]: p["Id"] for p in offered["Profiles"]}
    check("HD-1080p" in profiles and len(profiles) > 1, f"profiles: {sorted(profiles)}")
    check(len(targets) == 2 and "/media/anime-movies" in paths, f"targets: {paths}")
    check(sum(f["Suggested"] for f in targets) == 1, "one folder suggested")
    bad = act(key, "Approve", RootFolder="/media/elsewhere")
    check(not bad["Ok"] and "no longer offered" in bad["Message"], f"unknown folder refused: {bad['Message']}")
    bad = act(key, "Approve", RootFolder="/media/anime-movies", ProfileId=9999)
    check(not bad["Ok"] and "profile is no longer offered" in bad["Message"], f"unknown profile refused: {bad['Message']}")
    res = act(key, "Approve", RootFolder="/media/anime-movies", ProfileId=profiles["HD-1080p"])
    check(res["Ok"], f"approve: {res['Message']}")
    movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film in Radarr", timeout=60)
    check(movie["rootFolderPath"].rstrip("/") == "/media/anime-movies", f"Radarr folder: {movie['rootFolderPath']}")
    check(movie["qualityProfileId"] == profiles["HD-1080p"], f"profile {movie['qualityProfileId']} = the picked HD-1080p")
    c = wait_for(lambda: (read_now(), x := card(key)) and x["Step"] in ("Searching", "Approved") and x, "card searching", timeout=90, interval=3)

    # ---- 3. no files: request and Radarr entry go
    res = act(key, "RemoveRequest")
    check(res["Ok"] and "No files" in res["Message"] or res["Ok"], f"remove request: {res['Message']}")
    check(not r.get("/api/v3/movie", params={"tmdbId": FILM}), "Radarr entry deleted")
    check(not seerr_requests(lambda x: x["id"] == req["id"]), "Seerr request deleted")

    # ---- 4. Only in Seerr -> Add to Radarr (Seerr retry)
    if slow:
        forget_film()
        req = request_film()
        wait_for(lambda: (read_now(), x := card(key)) and x["Step"] == "PendingApproval" and x, "pending again", timeout=60, interval=2)
        check(act(key, "Approve", RootFolder="/media/movies")["Ok"], "approve into /media/movies")
        movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film in Radarr", timeout=60)
        radarr_server = next(x for x in s.get("/api/v1/service/radarr") if x["isDefault"] and not x["is4k"])
        default = s.get(f"/api/v1/service/radarr/{radarr_server['id']}")["server"]["activeProfileId"]
        check(movie["qualityProfileId"] == default, f"folder without a profile: the default profile {default}")
        r.delete(f"/api/v3/movie/{movie['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
        c = wait_for(lambda: (read_now(), x := card(key)) and x.get("Attention") == "NotInArr" and x, "Only in Seerr", timeout=900, interval=10)
        check(c["Tab"] == "Requested", "Only in Seerr sits on Requested")
        res = act(key, "AddToArr", RootFolder="/media/anime-movies")
        check(res["Ok"], f"add to Radarr: {res['Message']}")
        movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film back in Radarr", timeout=90)
        check(movie is not None and movie["rootFolderPath"].rstrip("/") == "/media/anime-movies", f"back in Radarr in {movie and movie['rootFolderPath']}")
        mine = seerr_requests(lambda x: x["media"].get("tmdbId") == FILM)
        check(len(mine) == 1 and mine[0]["requestedBy"]["id"] == req["requestedBy"]["id"] and mine[0]["status"] == 2,
              f"one approved Seerr request, still alice's: {[(x['id'], x['requestedBy'].get('displayName'), x['status']) for x in mine]}")
        res = act(key, "RemoveRequest")
        check(res["Ok"], f"clean up: {res['Message']}")

    # ---- 5. monitoring unchanged, no file deleted
    after = snapshot(r, so)
    changed = [k for k in before if k in after and before[k] != after[k]]
    check(not changed, f"monitored flags unchanged ({len(changed)} changed: {changed[:8]})")
    check(files_before <= files(r, so), "no file deleted")

    forget_film()
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
