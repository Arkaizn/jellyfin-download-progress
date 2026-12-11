"""Imported, but Jellyfin does not scan (TEST stack; spec: "Imported, not in Jellyfin yet").

The test stack is set up like a library on a network share: Jellyfin's real-time monitoring is off and Radarr sees
the films under /media/movies while Jellyfin sees /data/movies. The library mappings are cleared for this test, so
the plugin has to find the folder itself from the library folders.

  1. alice requests Caminandes: Llamigos, the admin approves it, and a film file is put into its Radarr folder;
     Radarr's rescan imports it. Jellyfin is not told.
  2. The plugin scans /data/movies/<film> by itself: the card shows the scan, then the film turns up in Jellyfin
     and the card becomes Ready.
  3. "Scan now" on a card that is no longer waiting says so.
Afterwards the film, its request and the mappings are put back as they were.

Usage: python3 -I test/e2e/import_scan.py
"""
from __future__ import annotations

import os
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

DATA = Path(__file__).resolve().parents[1] / "stack" / "data" / "media"
FILM = 406956  # Caminandes: Llamigos
SOURCE = DATA / "movies" / "Tears of Steel (2012)" / "Tears.of.Steel.2012.1080p.WEB-DL.x264-JDPTEST.mkv"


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

    def card(key: str) -> dict | None:
        return next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    mappings = jf.get("/DownloadProgress/Admin/Settings")["LibraryMappings"]
    key = f"movie:{FILM}"
    folder: Path | None = None
    try:
        jf.post("/DownloadProgress/Admin/Settings", {"LibraryMappings": []})
        media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        for m in r.get("/api/v3/movie", params={"tmdbId": FILM}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": FILM})
        s.post(f"/api/v1/request/{req['id']}/approve")
        movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": FILM})), None), "film in Radarr", timeout=60)
        r.put("/api/v3/movie/editor", {"movieIds": [movie["id"]], "monitored": False})  # no search: the file comes from here

        # ---- 1. "import": the file appears in Radarr's folder and Radarr takes it in; Jellyfin is not told
        folder = DATA / "movies" / Path(movie["path"]).name
        folder.mkdir(parents=True, exist_ok=True)
        os.link(SOURCE, folder / f"Caminandes.Llamigos.2016.1080p.WEB-DL.x264-JDPTEST.mkv")
        r.post("/api/v3/command", {"name": "RescanMovie", "movieId": movie["id"]})
        wait_for(lambda: r.get(f"/api/v3/movie/{movie['id']}").get("hasFile") or None, "Radarr has the file", timeout=120, interval=2)
        check(True, "Radarr imported the file")

        # ---- 2. the plugin scans the folder Jellyfin sees, without a mapping
        seen: list[str] = []

        def ready() -> dict | None:
            read_now()
            c = card(key)
            state = f"{c['Step']} {c.get('Attention')} {c.get('Scan')}" if c else "no card"
            if not seen or seen[-1] != state:
                seen.append(state)
                print("   card:", state, flush=True)
            return c if c and c["Step"] == "Ready" else None

        c = wait_for(ready, "card Ready after the plugin's scan", timeout=240, interval=3)
        check(any("/data/movies/" in x for x in seen), "the card showed the scan of the folder as Jellyfin sees it")
        check(bool(c.get("ItemId")), f"film in Jellyfin and the card is Ready ({c.get('ItemId')})")
        res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": key, "Action": "ScanNow"})
        check(not res["Ok"] and "not waiting" in res["Message"], f"Scan now on a ready card: {res['Message']}")
    finally:
        jf.post("/DownloadProgress/Admin/Settings", {"LibraryMappings": mappings})
        for m in r.get("/api/v3/movie", params={"tmdbId": FILM}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        if folder and folder.exists():
            shutil.rmtree(folder, ignore_errors=True)
        for x in s.get("/api/v1/request", params={"take": 100, "filter": "all"})["results"]:
            if x["media"].get("tmdbId") == FILM:
                s.delete(f"/api/v1/request/{x['id']}")
        media = (s.get(f"/api/v1/movie/{FILM}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        # only this film's item, checked by its TMDB id and its folder (deleting an item deletes its files)
        for i in jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Movie", "Fields": "ProviderIds,Path"})["Items"]:
            if i.get("ProviderIds", {}).get("Tmdb") == str(FILM) and folder and Path(i.get("Path", "")).parent.name == folder.name:
                jf.delete(f"/Items/{i['Id']}")
        read_now()
    if jf.get("/DownloadProgress/Admin/Settings")["LibraryMappings"] != mappings:
        failures.append("mappings not restored")
        print("FAIL mappings not restored")

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
