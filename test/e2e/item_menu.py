"""Open in Radarr/Sonarr from Jellyfin's own item menu, on the TEST stack: sets the link addresses to the host
ports the headless browser reaches, checks the endpoint's access rules, runs test/e2e/browser/item_menu.mjs, then
clears the addresses again.

Usage: python3 -I test/e2e/item_menu.py
"""
from __future__ import annotations

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import RADARR, SONARR, HttpError, jellyfin_admin, jellyfin_login, load_env  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    bob = jellyfin_login(env["JF_USER2"], env["JF_USER2_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def find(name: str, kind: str) -> str:
        r = jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": kind, "SearchTerm": name})
        return r["Items"][0]["Id"]

    film, show, plain = find("Tears of Steel", "Movie"), find("Pioneer One", "Series"), find("JDP Dummy 0001", "Movie")
    jf.post("/DownloadProgress/Admin/Settings", {"RadarrLinkUrl": RADARR, "SonarrLinkUrl": SONARR})
    try:
        r = jf.get(f"/DownloadProgress/Admin/ArrLink/{film}")
        check(r == {"App": "Radarr", "Page": f"{RADARR}/movie/133701", "Activity": f"{RADARR}/activity/queue"}, f"endpoint: {r}")
        try:
            bob.get(f"/DownloadProgress/Admin/ArrLink/{film}")
            check(False, "normal user refused")
        except HttpError as e:
            check(e.status == 403, f"normal user refused ({e.status})")
        rc = subprocess.run(["scripts/browser.sh", "item_menu.mjs", film, show, plain], cwd=ROOT, check=False).returncode
        check(rc == 0, "browser checks")
    finally:
        jf.post("/DownloadProgress/Admin/Settings", {"RadarrLinkUrl": "", "SonarrLinkUrl": ""})
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
