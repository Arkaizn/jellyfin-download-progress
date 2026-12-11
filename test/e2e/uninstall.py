"""Uninstall on the TEST stack: Jellyfin's own uninstall (DELETE /Plugins/{id}/{version}) runs the plugin's cleanup.

  1. A placeholder exists (approved request without a release).
  2. The plugin is uninstalled through Jellyfin's API: the placeholder folders leave every library and the
     placeholder is deleted on disk, before any restart.
  3. Reinstalls the plugin (scripts/deploy-test.sh) and adds the placeholder folders again, so the stack keeps working.

Usage: python3 -I test/e2e/uninstall.py
"""
from __future__ import annotations

import subprocess
import sys
import time
import urllib.parse
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB = 406956  # Caminandes: Llamigos, no release
KEY = f"movie:{TMDB}"
PH = ROOT / "test" / "stack" / "data" / "media" / "placeholders"
PLUGIN = "dc5f335b-3705-44fb-af5a-0537c88d8b7e"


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

    def placeholder_paths() -> list[str]:
        return [loc for v in jf.get("/Library/VirtualFolders") for loc in v["Locations"] if "/placeholders" in loc]

    def caminandes() -> list[Path]:
        return [p for p in (PH / "movies").iterdir() if p.name.startswith("Caminandes")]

    forget()
    req = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    s.post(f"/api/v1/request/{req['id']}/approve")
    wait_for(lambda: next((c for c in jf.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == KEY and c.get("BarItemIds")), None),
             "placeholder", timeout=90, interval=1)
    check(bool(caminandes()), "placeholder on disk")
    libs = [l["Name"] for l in jf.get("/DownloadProgress/Admin/Libraries")["Libraries"] if l["HasPlaceholderFolder"]]

    version = next(p["Version"] for p in jf.get("/Plugins") if p["Id"].replace("-", "") == PLUGIN.replace("-", ""))
    t0 = time.time()
    jf.call("DELETE", f"/Plugins/{PLUGIN}/{version}")
    print(f"   uninstall call took {time.time() - t0:.1f} s")
    check(placeholder_paths() == [], "no library has a placeholder folder after uninstalling")
    check(not caminandes(), "the placeholder is deleted on disk")

    subprocess.run([str(ROOT / "scripts/deploy-test.sh")], check=True, cwd=ROOT, capture_output=True)
    jf = wait_for(lambda: _try(jellyfin_admin), "Jellyfin back", timeout=180, interval=3)
    wait_for(lambda: _try(lambda: jf.get("/DownloadProgress/Admin/Libraries")), "plugin back", timeout=120, interval=3)
    for lib in libs:
        jf.post(f"/DownloadProgress/Admin/Libraries/{urllib.parse.quote(lib)}/AddPlaceholderFolder")
    check(len(placeholder_paths()) == len(libs), "reinstalled, placeholder folders added again")
    forget()
    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


def _try(f):
    try:
        return f()
    except Exception:  # noqa: BLE001 - Jellyfin restarting
        return None


if __name__ == "__main__":
    sys.exit(main())
