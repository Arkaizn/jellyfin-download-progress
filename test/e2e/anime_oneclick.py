"""One-click placeholder folder without a restart, and anime mapping (spec: library mapping, OQ4/OQ5).

  1. The Anime Movies library loses its placeholder path (removed through Jellyfin's API).
  2. The admin clicks "add placeholder folder" (POST Admin/Libraries/{name}/AddPlaceholderFolder): no restart.
  3. alice requests a film; the admin sends it to Radarr's anime root folder and approves it on the plugin.
  4. Its placeholder shows up in Anime Movies (not in Movies), and the card carries the item ids for poster bars.

Caminandes: Llamigos has no release in the fake indexer, so it stays at Searching with its placeholder.

Usage: python3 -I test/e2e/anime_oneclick.py
"""
from __future__ import annotations

import sys
import urllib.parse
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB = 406956
KEY = f"movie:{TMDB}"
LIB = "Anime Movies"
ANIME_ROOT = "/media/anime-movies"


def main() -> int:
    env = load_env()
    jf, s, r = jellyfin_admin(), seerr_admin(), radarr()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def clean() -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{TMDB}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    def library(name: str) -> dict:
        return next(l for l in jf.get("/DownloadProgress/Admin/Libraries")["Libraries"] if l["Name"] == name)

    def lib_id(name: str) -> str:
        return next(v["ItemId"] for v in jf.get("/Library/VirtualFolders") if v["Name"] == name)

    def found_in(name: str) -> list[str]:
        q = urllib.parse.urlencode({"ParentId": lib_id(name), "Recursive": "true", "IncludeItemTypes": "Movie",
                                    "SearchTerm": "Caminandes"})
        return [i["Id"] for i in jf.get(f"/Items?{q}")["Items"]]

    clean()
    # 1. lose the placeholder path
    folder = library(LIB)["PlaceholderFolder"]
    q = urllib.parse.urlencode({"name": LIB, "path": folder, "refreshLibrary": "false"})
    jf.call("DELETE", f"/Library/VirtualFolders/Paths?{q}")
    check(not library(LIB)["HasPlaceholderFolder"], "Anime Movies has lost its placeholder folder")

    # 2. one click
    res = jf.post(f"/DownloadProgress/Admin/Libraries/{urllib.parse.quote(LIB)}/AddPlaceholderFolder")
    check(res.get("Ok") is True, f"one-click add: {res}")
    check(library(LIB)["HasPlaceholderFolder"], "Anime Movies has its placeholder folder again")

    # 3. request into the anime root folder, approve on the plugin
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    radarr_server = next(x for x in s.get("/api/v1/settings/radarr") if x.get("isDefault"))
    s.put(f"/api/v1/request/{req['id']}", {"mediaType": "movie", "serverId": radarr_server["id"],
                                          "profileId": radarr_server["activeProfileId"], "rootFolder": ANIME_ROOT})
    wait_for(lambda: next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"]
                           if c["Key"] == KEY and c["Step"] == "PendingApproval"), None), "pending card", timeout=30, interval=0.5)
    res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": KEY, "Action": "Approve"})
    check(res["Ok"], f"approve on the plugin: {res['Message']}")
    movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": TMDB})), None), "film in Radarr", timeout=30)
    check(movie["rootFolderPath"].rstrip("/") == ANIME_ROOT, f"Radarr root folder {movie['rootFolderPath']}")

    # 4. placeholder in Anime Movies, and bars
    ids = wait_for(lambda: found_in(LIB) or None, "placeholder item in Anime Movies", timeout=60, interval=1)
    check(bool(ids), f"placeholder visible in Anime Movies: {ids}")
    check(not found_in("Movies"), "not in Movies")
    card = wait_for(lambda: next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"]
                                  if c["Key"] == KEY and c.get("BarItemIds")), None), "card with bar ids", timeout=60, interval=1)
    norm = {i.replace("-", "") for i in card["BarItemIds"]}
    check(bool(norm & {i.replace("-", "") for i in ids}), "card's bar ids point at the placeholder item")
    print(f"   card step: {card['Step']}")

    clean()
    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
