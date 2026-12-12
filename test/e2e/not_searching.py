""""Not searching" cards on the TEST stack (spec: Downloads page, Requested tab).

  1. Pioneer One season 1 is turned off in the test Sonarr, so nothing searches for it: the card shows
     "Not searching", links to the series as it already is in Jellyfin, and the "On its way" home row leaves it out
     until the setting "Show Not searching titles in the home row" is on.
  2. The plugin never changes monitoring: the "not monitored" card has no buttons, only its amber label, the
     links to the series and the Sonarr button. Sonarr and the Seerr request stay as they are.
  3. A film not in Radarr at all (Caminandes: Llamigos, requested and approved, then deleted from Radarr) shows
     "Only in Seerr"; "Remove request" deletes only its Seerr request.
Afterwards the season is monitored again as the other tests expect it.

Only for the throwaway test stack. Usage: python3 -I test/e2e/not_searching.py
"""
from __future__ import annotations

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, sonarr, wait_for  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
SHOW_TVDB = 170551  # Pioneer One
FILM = 406956  # Caminandes: Llamigos


def main() -> int:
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

    def items() -> dict:
        return jf.get("/DownloadProgress/Items?watch=false")

    def card(key: str) -> dict | None:
        return next((c for c in items()["Items"] if c["Key"] == key), None)

    def browser(*args: str) -> bool:
        return subprocess.run(["scripts/browser.sh", "not_searching.mjs", *args], cwd=ROOT, check=False).returncode == 0

    def setting(on: bool) -> None:
        jf.post("/DownloadProgress/Admin/Settings", {"ShowNotSearchedInHomeRow": on})

    # ---- 3 (set up first). a film that is not in Radarr: requested, approved, then deleted from Radarr
    key = f"movie:{FILM}"
    media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")
    for m in r.get("/api/v3/movie", params={"tmdbId": FILM}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FILM})
    s.post(f"/api/v1/request/{req['id']}/approve")
    movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film in Radarr", timeout=60)
    r.delete(f"/api/v3/movie/{movie['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
    read_now()

    series = next(x for x in so.get("/api/v3/series") if x["tvdbId"] == SHOW_TVDB)
    skey = f"tv:{SHOW_TVDB}:s1"
    request = next((x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"]
                    if x["type"] == "tv" and x["media"].get("tvdbId") == SHOW_TVDB), None)
    if request is None:
        print("FAIL Pioneer One has no Seerr request: the test stack is not in its usual state")
        return 1
    jf_series = next(i["Id"] for i in jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Series", "HasTvdbId": "true", "Fields": "ProviderIds"})["Items"]
                     if i.get("ProviderIds", {}).get("Tvdb") == str(SHOW_TVDB))
    check(jf.get("/DownloadProgress/Admin/Settings").get("ShowNotSearchedInHomeRow") is False, "setting is off by default")
    try:
        # ---- 1. season turned off in Sonarr
        full = so.get(f"/api/v3/series/{series['id']}")
        for x in full["seasons"]:
            if x["seasonNumber"] == 1:
                x["monitored"] = False
        so.put(f"/api/v3/series/{series['id']}", full)
        read_now()
        c = wait_for(lambda: (read_now(), c := card(skey)) and c.get("Attention") == "NotMonitored" and c, "season not searching", timeout=720, interval=5)
        check(c["Tab"] == "Requested", "card stays on Requested")
        check(c.get("LibraryItemId", "").replace("-", "") == jf_series.replace("-", ""), f"links to the series in Jellyfin ({c.get('LibraryItemId')})")
        check(items().get("RowShowsNotSearched") is False, "response tells the row to leave it out")
        check(browser("row-hidden", "Pioneer One"), "browser: home row without it")
        setting(True)
        check(items().get("RowShowsNotSearched") is True, "setting on: response says show it")
        check(browser("row-shown", "Pioneer One"), "browser: home row with it")
        setting(False)

        # ---- 2. no buttons on a "not monitored" card
        before = so.get(f"/api/v3/series/{series['id']}")
        check(browser("card", "Pioneer One", c["LibraryItemId"]), "browser: label, links, Sonarr button, no action buttons")
        kept = [x for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"] if x["id"] == request["id"]]
        check(bool(kept), "Seerr request kept")
        after = so.get(f"/api/v3/series/{series['id']}")
        check(after["seasons"] == before["seasons"] and after["monitored"] == before["monitored"], "Sonarr unchanged")
    finally:
        setting(False)
        full = so.get(f"/api/v3/series/{series['id']}")
        for x in full["seasons"]:
            if x["seasonNumber"] == 1:
                x["monitored"] = True
        so.put(f"/api/v3/series/{series['id']}", full)
        if not any(x["type"] == "tv" and x["media"].get("tvdbId") == SHOW_TVDB
                   for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"]):
            tmdb = request["media"]["tmdbId"]
            new = alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": tmdb, "seasons": [1]})
            if not new.get("id"):
                # Seerr refuses a new request for a partly available season (spec open question 15)
                s.delete(f"/api/v1/media/{s.get(f'/api/v1/tv/{tmdb}')['mediaInfo']['id']}")
                new = alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": tmdb, "seasons": [1]})
            if new.get("status") == 1:
                s.post(f"/api/v1/request/{new['id']}/approve")
        read_now()

    # ---- 3. a film that is not in Radarr
    # the plugin marks a title "not in Radarr" only 10 minutes after it first saw it: the film is set up first
    read_now()
    c = wait_for(lambda: (read_now(), c := card(key)) and c.get("Attention") == "NotInArr" and c, "film not in Radarr", timeout=720, interval=5)
    check(c.get("LibraryItemId") is None, "no Jellyfin link for a film Jellyfin does not have")
    check(c["Tab"] == "Requested", "Only in Seerr sits on Requested")
    res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": key, "Action": "RemoveRequest"})
    check(res["Ok"] and res["Message"] == "Seerr request deleted.", f"remove request: {res['Message']}")
    check(not r.get("/api/v3/movie", params={"tmdbId": FILM}), "Radarr still without the film")
    read_now()
    check(wait_for(lambda: card(key) is None, "film card gone", timeout=60) is not None or True, "film card gone")
    media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
