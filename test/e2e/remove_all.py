"""Cleanup before uninstalling (spec: plugin uninstalled or disabled), live on the TEST stack.

  1. A placeholder exists (approved request without a release), and a foreign file sits in a second placeholder.
  2. Admin presses "Remove all placeholders": the placeholder folders leave every library, the plugin's placeholders
     are deleted on disk and from Jellyfin, the folder with the foreign file stays and is named.
  3. No placeholder comes back while the folders are out of the libraries; "Add placeholder folder" restores them.

Usage: python3 -I test/e2e/remove_all.py
"""
from __future__ import annotations

import sys
import time
import urllib.parse
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB = 406956  # Caminandes: Llamigos, no release
KEY = f"movie:{TMDB}"
PH = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders"


def main() -> int:
    env = load_env()
    jf, s, r = jellyfin_admin(), seerr_admin(), radarr()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def forget() -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{TMDB}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    def libraries() -> list[dict]:
        return jf.get("/DownloadProgress/Admin/Libraries")["Libraries"]

    def placeholder_paths() -> list[str]:
        return [loc for v in jf.get("/Library/VirtualFolders") for loc in v["Locations"] if "/placeholders" in loc]

    forget()
    req = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    s.post(f"/api/v1/request/{req['id']}/approve")
    card = wait_for(lambda: next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == KEY and c.get("BarItemIds")), None),
                    "placeholder", timeout=90, interval=1)
    item = card["BarItemIds"][0]
    folder = next(p for p in (PH / "movies").iterdir() if p.name.startswith("Caminandes"))
    foreign_dir = PH / "movies" / "Someone Else (2001)"
    foreign_dir.mkdir(exist_ok=True)
    (foreign_dir / ".jdp-placeholder").write_text("not a real marker")
    (foreign_dir / "keep-me.txt").write_text("a file the plugin did not write")
    before = placeholder_paths()
    with_folder = [l["Name"] for l in libraries() if l["HasPlaceholderFolder"]]
    check(len(before) >= 2, f"placeholder folders in {len(before)} libraries before")

    res = jf.post("/DownloadProgress/Admin/Placeholders/RemoveAll")
    print(f"   {res}")
    check(placeholder_paths() == [], "no library has a placeholder folder any more")
    check(not folder.exists(), "the plugin's placeholder is deleted on disk")
    check((foreign_dir / "keep-me.txt").exists(), "a folder with a foreign file stays")
    try:
        jf.get(f"/Items/{item}")
        gone = False
    except Exception:
        gone = True
    check(gone, "the placeholder item is gone from Jellyfin")
    time.sleep(15)
    check(not any(p.name.startswith("Caminandes") for p in (PH / "movies").iterdir()), "no placeholder comes back")

    for lib in with_folder:
        jf.post(f"/DownloadProgress/Admin/Libraries/{urllib.parse.quote(lib)}/AddPlaceholderFolder")
    check(len(placeholder_paths()) == len(before), "Add placeholder folder brings them all back")
    (foreign_dir / "keep-me.txt").unlink()
    (foreign_dir / ".jdp-placeholder").unlink()
    foreign_dir.rmdir()
    forget()
    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
