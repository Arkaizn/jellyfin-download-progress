"""Play on a placeholder plays the "not ready yet" clip in Jellyfin Web (spec acceptance; TV apps are checked by hand).

Usage: python3 -I test/e2e/play_placeholder.py
"""
from __future__ import annotations

import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB = 406956  # no release: stays at Searching with its placeholder
KEY = f"movie:{TMDB}"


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

    forget()
    req = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    s.post(f"/api/v1/request/{req['id']}/approve")
    card = wait_for(lambda: next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"]
                                  if c["Key"] == KEY and c.get("BarItemIds")), None), "placeholder item", timeout=60, interval=1)
    item = card["BarItemIds"][0]
    out = subprocess.run([str(ROOT / "scripts" / "browser.sh"), "play_placeholder.mjs", item],
                         capture_output=True, text=True, timeout=240).stdout
    line = next((x for x in out.splitlines() if x.startswith("{")), None)
    print("   " + (line or out[-400:]))
    info = json.loads(line) if line else {}
    check(info.get("error") is None and info.get("time", 0) > 1, f"the clip plays ({info.get('time', 0):.1f} s in)")
    check(0 < (info.get("duration") or 0) < 120, f"it is the short clip ({info.get('duration')} s)")
    forget()
    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
