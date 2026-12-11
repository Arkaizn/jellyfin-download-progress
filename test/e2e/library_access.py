"""Library access on the TEST stack (spec: a normal user sees only titles of libraries they can open).

Creates (once) a third user, carol, with access to every library except "Movies". Then:
  1. carol's Downloads response holds no title of the Movies library, not even its id, title or poster;
     the show in "Shows" is there. Her count leaves Movies titles out.
  2. In a headless browser, carol's "On its way" row and Downloads page show only what she may see.
  3. The admin and bob (all libraries) still see every card.

Usage: python3 -I test/e2e/library_access.py
"""
from __future__ import annotations

import json
import secrets
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import jellyfin_admin, jellyfin_login, load_env, save_env  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
HIDDEN_LIBRARY = "Movies"


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    # carol: every library but Movies
    if "JF_USER3" not in env:
        env = save_env({"JF_USER3": "carol", "JF_USER3_PASS": secrets.token_urlsafe(18)})
    users = {u["Name"]: u for u in jf.get("/Users")}
    carol_user = users.get(env["JF_USER3"]) or jf.post("/Users/New", {"Name": env["JF_USER3"], "Password": env["JF_USER3_PASS"]})
    folders = jf.get("/Library/VirtualFolders")
    allowed = [f["ItemId"] for f in folders if f["Name"] != HIDDEN_LIBRARY]
    policy = jf.get(f"/Users/{carol_user['Id']}")["Policy"]
    policy.update({"EnableAllFolders": False, "EnabledFolders": allowed, "IsAdministrator": False})
    jf.post(f"/Users/{carol_user['Id']}/Policy", policy)
    carol = jellyfin_login(env["JF_USER3"], env["JF_USER3_PASS"])
    bob = jellyfin_login(env["JF_USER2"], env["JF_USER2_PASS"])

    # which cards are in Movies: the ones whose title Jellyfin files under that library, or mapped there
    movies_root = next(f for f in folders if f["Name"] == HIDDEN_LIBRARY)["ItemId"]
    in_movies = {i["Name"] for i in jf.get("/Items", params={"ParentId": movies_root, "Recursive": "true", "IncludeItemTypes": "Movie"})["Items"]}
    mappings = jf.get("/DownloadProgress/Admin/Settings")["LibraryMappings"]
    movies_mapped = any(m["LibraryName"] == HIDDEN_LIBRARY and m["Source"] == "radarr" for m in mappings)
    admin_cards = jf.get("/DownloadProgress/Items?watch=false")["Items"]
    hidden = [c for c in admin_cards if c["Kind"] == "movie" and (c["Title"] in in_movies or movies_mapped)]
    shown = [c for c in admin_cards if c["Kind"] == "season"]
    check(bool(hidden) and bool(shown), f"test data: {len(hidden)} film card(s) in Movies, {len(shown)} show card(s)")

    raw = carol.call("GET", "/DownloadProgress/Items?watch=false", raw=True).decode()
    mine = json.loads(raw)["Items"]
    keys = {c["Key"] for c in mine}
    check(all(c["Key"] not in keys for c in hidden), f"carol gets no Movies card ({sorted(keys)})")
    check(all(c["Key"] in keys for c in shown), "carol gets the show card")
    leaked = [s for c in hidden for s in [c["Title"], c["Key"], *(c.get("BarItemIds") or []), c.get("ItemId") or "", c.get("PosterUrl") or ""] if s and s in raw]
    check(not leaked, f"nothing of a Movies title in carol's response {leaked}")
    count = carol.get("/DownloadProgress/Count")
    active_visible = sum(1 for c in mine if c["Tab"] == "Active")
    check(count["Active"] == active_visible, f"carol's count only counts what she may see ({count['Active']})")
    check(len(bob.get("/DownloadProgress/Items?watch=false")["Items"]) == len(admin_cards), "bob (all libraries) sees every card")
    check(len(jf.get("/DownloadProgress/Items?watch=false")["Items"]) == len(admin_cards), "the admin sees every card")

    titles = [c["Title"] for c in hidden]
    rc = subprocess.run(["scripts/browser.sh", "library_access.mjs", json.dumps(titles), json.dumps([c["Title"] for c in shown])], cwd=ROOT, check=False).returncode
    check(rc == 0, "browser: carol's home row and Downloads page")
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
