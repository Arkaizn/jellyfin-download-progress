"""Downloads added in Radarr without a request (spec: arr-only downloads, grace period 30 s).

  slow: Sprite Fright, SABnzbd limited -> the card appears for admins, the placeholder only after 30 s
  fast: Elephants Dream as a local torrent -> finishes inside the grace period, never gets a placeholder

Usage: python3 -I test/e2e/arr_only.py
"""
from __future__ import annotations

import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import jellyfin_admin, jellyfin_login, load_env, qbit, radarr, sab, seerr_admin, wait_for  # noqa: E402

PLACEHOLDERS = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders" / "movies"
SLOW = (891761, "Sprite Fright")
FAST = (9761, "Elephants Dream")
GRACE = 30


def main() -> int:
    env = load_env()
    jf, r, s = jellyfin_admin(), radarr(), seerr_admin()
    alice = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def forget(tmdb: int, title: str) -> None:
        for m in r.get("/api/v3/movie", params={"tmdbId": tmdb}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        dotted = title.replace(" ", ".")
        for slot in sab("queue")["queue"]["slots"]:
            if dotted in slot["filename"]:
                sab("queue", name="delete", value=slot["nzo_id"], del_files=1)
        for slot in sab("history")["history"]["slots"]:
            if dotted in slot["name"]:
                sab("history", name="delete", value=slot["nzo_id"], del_files=1)
        q = qbit()
        hashes = [t["hash"] for t in q.get("/api/v2/torrents/info") if dotted in t["name"]]
        if hashes:
            q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hashes), "deleteFiles": "true"})

    def add_in_radarr(tmdb: int) -> None:
        movie = r.get("/api/v3/movie/lookup/tmdb", params={"tmdbId": tmdb})
        movie.update({"qualityProfileId": 1, "rootFolderPath": "/media/movies", "monitored": True,
                      "minimumAvailability": "released", "addOptions": {"searchForMovie": True}})
        r.post("/api/v3/movie", movie)

    def card(tmdb: int, client=jf) -> dict | None:
        return next((c for c in client.get("/DownloadProgress/Items?watch=false")["Items"] if c["Key"] == f"movie:{tmdb}"), None)

    def placeholder(title: str) -> Path | None:
        return next((p for p in PLACEHOLDERS.glob(f"{title}*") if (p / ".jdp-placeholder").exists()), None)

    # ---- slow download: placeholder only after the grace period
    tmdb, title = SLOW
    forget(tmdb, title)
    sab("config", name="speedlimit", value="100K")
    time.sleep(3)
    add_in_radarr(tmdb)
    t0 = time.time()
    c = wait_for(lambda: (x := card(tmdb)) and x["Step"] in ("Grabbed", "Downloading") and x, "arr-only card", timeout=60, interval=0.5)
    seen = time.time() - t0
    check(c["ArrOnly"], f"card marked as added in Radarr without a request (after {seen:.1f} s)")
    check(card(tmdb, alice) is not None, "the card is visible to a normal user too")
    early = None
    while time.time() - t0 < GRACE - 5:
        early = early or placeholder(title)
        time.sleep(0.5)
    check(early is None, f"no placeholder during the first {GRACE - 5} s")
    folder = wait_for(lambda: placeholder(title), "placeholder after the grace period", timeout=150, interval=0.5)
    after = time.time() - t0
    check(folder is not None and after >= GRACE, f"placeholder written {after:.0f} s after the grab")
    forget(tmdb, title)
    sab("config", name="speedlimit", value="")
    wait_for(lambda: placeholder(title) is None or None, "placeholder removed with the download", timeout=180, interval=2)
    check(placeholder(title) is None, "placeholder gone after the download was removed")

    # ---- fast download: done inside the grace period, never a placeholder
    tmdb, title = FAST
    forget(tmdb, title)
    time.sleep(3)
    add_in_radarr(tmdb)
    t0 = time.time()
    ever = None
    done = None
    while time.time() - t0 < 180 and not done:
        ever = ever or placeholder(title)
        x = card(tmdb)
        if x and x["Step"] in ("WaitingForJellyfin", "Ready"):
            done = x
        time.sleep(0.5)
    check(done is not None, f"fast download imported ({(time.time() - t0):.0f} s)")
    check(ever is None, "never got a placeholder")
    if done and done["Step"] != "Ready":
        wait_for(lambda: (x := card(tmdb)) and x["Step"] == "Ready" and x, "ready", timeout=180, interval=2)
    check((card(tmdb) or {}).get("Step") == "Ready", "card ends as Ready")

    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
