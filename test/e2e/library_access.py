"""Library access on the TEST stack (spec: a normal user sees only titles of libraries they can open).

Creates (once) a third user, carol, with access to every library except "Movies". Then:
  1. carol's Downloads response holds no title of the Movies library, not even its id, title or poster;
     the show in "Shows" is there. Her count leaves Movies titles out.
  2. In a headless browser, carol's "On its way" row and Downloads page show only what she may see.
  3. The admin and bob (all libraries) still see every card.
  4. Own request while the library is unknown (decision 45): carol requests Sintel (TMDB 45745) in Seerr. While
     it waits for approval, carol sees her card (title, poster, state, nothing more: no names, no item ids) and it
     counts for her; dave (same libraries as carol) does not see it. Once approved, Radarr files it under
     /media/movies, mapped to Movies: now the library is known and carol cannot open it. She keeps her own card,
     marked NoAccess, without any Jellyfin id (no links, no Jellyfin pill), not counted; dave still sees nothing.

Usage: python3 -I test/e2e/library_access.py
"""
from __future__ import annotations

import json
import secrets
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import Client, JELLYFIN, jellyfin_admin, jellyfin_login, load_env, radarr, save_env, seerr_admin, seerr_login, wait_for  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
HIDDEN_LIBRARY = "Movies"
SINTEL = 45745  # a film nothing else uses; its Radarr folder /media/movies maps to Movies


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    # carol and dave: every library but Movies
    folders = jf.get("/Library/VirtualFolders")
    allowed = [f["ItemId"] for f in folders if f["Name"] != HIDDEN_LIBRARY]

    def limited(key: str, name: str):
        nonlocal env
        if key not in env:
            env = save_env({key: name, f"{key}_PASS": secrets.token_urlsafe(18)})
        users = {u["Name"]: u for u in jf.get("/Users")}
        user = users.get(env[key]) or jf.post("/Users/New", {"Name": env[key], "Password": env[f"{key}_PASS"]})
        policy = jf.get(f"/Users/{user['Id']}")["Policy"]
        policy.update({"EnableAllFolders": False, "EnabledFolders": allowed, "IsAdministrator": False})
        jf.post(f"/Users/{user['Id']}/Policy", policy)
        return jellyfin_login(env[key], env[f"{key}_PASS"])

    carol = limited("JF_USER3", "carol")
    dave = limited("JF_USER4", "dave")
    bob = jellyfin_login(env["JF_USER2"], env["JF_USER2_PASS"])

    # which cards are in Movies: the ones whose title Jellyfin files under that library, or mapped there
    movies_root = next(f for f in folders if f["Name"] == HIDDEN_LIBRARY)["ItemId"]
    in_movies = {i["Name"] for i in jf.get("/Items", params={"ParentId": movies_root, "Recursive": "true", "IncludeItemTypes": "Movie"})["Items"]}
    mappings = jf.get("/DownloadProgress/Admin/Settings")["LibraryMappings"]
    movies_mapped = any(m["LibraryName"] == HIDDEN_LIBRARY and m["Source"] == "radarr" for m in mappings)
    admin_cards = jf.get("/DownloadProgress/Items?watch=false")["Items"]
    hidden = [c for c in admin_cards if c["Kind"] == "movie" and (c["Title"] in in_movies or movies_mapped)]
    # the show in "Shows" that the test stack always has (other show cards may still lack a Sonarr entry, and a
    # card whose library cannot be told yet stays hidden from users with limited access, decision 45)
    shown = [c for c in admin_cards if c["Key"] == "tv:170551:s1"]
    check(bool(hidden) and bool(shown), f"test data: {len(hidden)} film card(s) in Movies, {len(shown)} show card(s)")

    raw = carol.call("GET", "/DownloadProgress/Items?watch=false", raw=True).decode()
    mine = json.loads(raw)["Items"]
    keys = {c["Key"] for c in mine}
    check(all(c["Key"] not in keys for c in hidden), f"carol gets no Movies card ({sorted(keys)})")
    check(all(c["Key"] in keys for c in shown), "carol gets the show card")
    leaked = [s for c in hidden for s in [c["Title"], c["Key"], *(c.get("BarItemIds") or []), c.get("ItemId") or "", c.get("PosterUrl") or ""] if s and s in raw]
    check(not leaked, f"nothing of a Movies title in carol's response {leaked}")
    count = carol.get("/DownloadProgress/Count")
    # a normal user's badge counts her own visible titles on Active, without the "Not found" section
    active_visible = sum(1 for c in mine if c["Tab"] == "Active" and c["Mine"] and c.get("Attention") != "NoReleaseFound")
    check(count["Active"] == active_visible, f"carol's count only counts her own titles she may see ({count['Active']} = {active_visible})")
    check(len(bob.get("/DownloadProgress/Items?watch=false")["Items"]) == len(admin_cards), "bob (all libraries) sees every card")
    check(len(jf.get("/DownloadProgress/Items?watch=false")["Items"]) == len(admin_cards), "the admin sees every card")

    titles = [c["Title"] for c in hidden]
    rc = subprocess.run(["scripts/browser.sh", "library_access.mjs", json.dumps(titles), json.dumps([c["Title"] for c in shown])], cwd=ROOT, check=False).returncode
    check(rc == 0, "browser: carol's home row and Downloads page")

    # ---- 4. carol's own request while its library is unknown
    s, r = seerr_admin(), radarr()
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    hook = Client(JELLYFIN, {"Authorization": f"Bearer {secret}"})
    key = f"movie:{SINTEL}"

    def forget() -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": SINTEL}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "false", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{SINTEL}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    def card(client) -> dict | None:
        return next((c for c in client.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == key), None)

    forget()
    try:
        seerr_login(env["JF_USER3"], env["JF_USER3_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": SINTEL})
        hook.post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})
        wait_for(lambda: (c := card(jf)) and c["Step"] == "PendingApproval", "pending Sintel card", timeout=60, interval=1)
        own = card(carol)
        check(own is not None and own["Mine"], "carol sees her own pending request (library not known yet)")
        if own:
            extra = {k: own.get(k) for k in ("Requesters", "LibraryItemId", "ItemId", "BarItemIds", "Downloads", "AttentionDetail", "ArrUrl", "ClientUrl") if own.get(k)}
            check(not extra, f"her card holds only title, poster and state {extra or ''}")
        check(card(dave) is None, "dave (same libraries) does not see carol's pending request")
        check(carol.get("/DownloadProgress/Count")["Mine"] >= (1 if own and own["Tab"] == "Active" else 0), "it counts for carol where it sits")
        res = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": key, "Action": "Approve"})
        check(res["Ok"], f"approved: {res['Message']}")
        wait_for(lambda: r.get("/api/v3/movie", params={"tmdbId": SINTEL}) or None, "Sintel in Radarr", timeout=60)
        kept = wait_for(lambda: (hook.post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"}),
                                 (c := card(carol)) is not None and c.get("NoAccess") and c)[1] or None,
                        "carol's card marked NoAccess once Radarr files it under Movies", timeout=120, interval=3)
        check(bool(kept), "library known (Movies) and closed to her: she keeps her own card, marked NoAccess")
        if kept:
            ids = {k: kept.get(k) for k in ("ItemId", "LibraryItemId", "BarItemIds", "Requesters") if kept.get(k)}
            check(not ids, f"no Jellyfin id or names on it {ids or ''}")
            check("Movies" not in json.dumps(kept), "the library is not named")
        check(card(dave) is None, "dave still does not see it")
        mine_active = [c for c in carol.get("/DownloadProgress/Items?watch=false")["Items"] if c["Tab"] == "Active" and c["Mine"] and not c.get("NoAccess")]
        check(carol.get("/DownloadProgress/Count")["Active"] == len(mine_active), "her badge leaves the NoAccess card out")
        rc = subprocess.run(["scripts/browser.sh", "library_access.mjs", "[]", "[]", kept["Title"] if kept else ""], cwd=ROOT, check=False).returncode
        check(rc == 0, "browser: her card shows the note, no links, no Jellyfin pill; the home row shows it as No access")
    finally:
        forget()
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
