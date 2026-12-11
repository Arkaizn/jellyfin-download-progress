"""Latency on the TEST stack, for docs/latency.md (spec: Speed).

  progress  SABnzbd's own percentage -> the bar on the Downloads page in a headless browser (alice), 10 samples.
            SABnzbd is polled every 0.1 s, the bar every 50 ms, both on this machine's clock.
  qbit      the same for qBittorrent (Elephants Dream added straight in Radarr, 1 MB/s limit).
  ready     Radarr's import -> the card says Ready (placeholder swapped, film playable), 5 samples.
  steps     Seerr approval (API call returns) -> the card leaves "pending approval" in the plugin's response,
            10 samples, with an unreleased film so nothing downloads.

Usage: python3 -I test/e2e/latency.py [all|sab|qbit|steps|ready]   (prints medians, writes test/e2e/out/latency.json)
"""
from __future__ import annotations

import json
import statistics
import subprocess
import sys
import threading
import time
from datetime import date, timedelta
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import jellyfin_admin, load_env, qbit, radarr, sab, seerr_admin, seerr_login, wait_for  # noqa: E402

TEARS = "movie:133701"
ELEPHANTS = 9761


def grab(r, movie_id: int, protocol: str) -> None:
    """Grabs the movie's release like the interactive search does; Radarr's automatic search now and then grabs
    nothing for an accepted release, which is not what this probe measures."""
    release = wait_for(lambda: next((x for x in r.get("/api/v3/release", params={"movieId": movie_id})
                                     if x["protocol"] == protocol and not x.get("rejections")), None),
                       "release", timeout=120, interval=5)
    r.post("/api/v3/release", {"guid": release["guid"], "indexerId": release["indexerId"]})


def bar_latency(key: str, percent, n: int = 10) -> list[float]:
    """Seconds from the client reporting a new whole percent (percent() -> int | None) to the bar showing it."""
    lines: list[str] = []
    proc = subprocess.Popen([str(ROOT / "scripts/browser.sh"), "latency_bar.mjs", key, "240"],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    threading.Thread(target=lambda: [lines.append(x.strip()) for x in proc.stdout], daemon=True).start()
    wait_for(lambda: "READY" in lines, "browser on the Downloads page", timeout=120, interval=0.5)
    changes: list[tuple[float, int]] = []
    last = None
    t_end = time.time() + 200
    while time.time() < t_end and len(changes) < n + 2:
        p = percent()
        if p is not None and p != last:
            if last is not None:
                changes.append((time.time(), p))
            last = p
        time.sleep(0.1)
    time.sleep(5)
    proc.kill()
    bars = [json.loads(x) for x in lines if x.startswith("{")]
    out = []
    for t_c, p in changes[:n]:
        t_b = next((b["t"] for b in bars if b["t"] >= t_c - 0.05 and b["w"] >= p), None)
        if t_b is not None:
            out.append(round(max(0.0, t_b - t_c), 2))
    return out


def progress_samples() -> list[float]:
    subprocess.run([sys.executable, "-I", str(ROOT / "test/e2e/stage_look.py"), "400K"], check=True, cwd=ROOT, capture_output=True)

    def percent():
        slot = next((s for s in sab("queue")["queue"]["slots"] if "Tears.of.Steel" in s["filename"]), None)
        return int(slot["percentage"]) if slot else None

    try:
        return bar_latency(TEARS, percent)
    finally:
        subprocess.run([sys.executable, "-I", str(ROOT / "test/e2e/stage_look.py"), "off"], cwd=ROOT, capture_output=True)


def qbit_samples() -> list[float]:
    """Elephants Dream as a torrent, added straight in Radarr, qBittorrent held to 1 MB/s."""
    r, s, q = radarr(), seerr_admin(), qbit()

    def forget():
        for m in r.get("/api/v3/movie", params={"tmdbId": ELEPHANTS}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{ELEPHANTS}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        q = qbit()  # a fresh session: a long run outlives the old one
        hashes = [t["hash"] for t in q.get("/api/v2/torrents/info") if "Elephants.Dream" in t["name"]]
        if hashes:
            q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hashes), "deleteFiles": "true"})

    forget()
    q.post_form("/api/v2/transfer/setDownloadLimit", {"limit": str(1024 * 1024)})
    try:
        movie = r.get("/api/v3/movie/lookup/tmdb", params={"tmdbId": ELEPHANTS})
        movie.update({"qualityProfileId": 1, "rootFolderPath": "/media/movies", "monitored": True,
                      "minimumAvailability": "released", "addOptions": {"searchForMovie": True}})
        movie["addOptions"]["searchForMovie"] = False
        added = r.post("/api/v3/movie", movie)
        grab(r, added["id"], "torrent")

        def percent():
            t = next((t for t in q.get("/api/v2/torrents/info") if "Elephants.Dream" in t["name"]), None)
            return int(t["progress"] * 100) if t and t["state"] in ("downloading", "forcedDL") else None

        wait_for(percent, "torrent downloading", timeout=120, interval=1)
        return bar_latency(f"movie:{ELEPHANTS}", percent)
    finally:
        q.post_form("/api/v2/transfer/setDownloadLimit", {"limit": "0"})
        forget()


def ready_samples(n: int = 5) -> list[float]:
    """Radarr's import (its history date) -> the card says Ready, i.e. the targeted refresh found a playable film."""
    from datetime import datetime
    jf, r, s = jellyfin_admin(), radarr(), seerr_admin()

    def forget():
        for m in r.get("/api/v3/movie", params={"tmdbId": ELEPHANTS}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{ELEPHANTS}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")
        q = qbit()  # a fresh session: a long run outlives the old one
        hashes = [t["hash"] for t in q.get("/api/v2/torrents/info") if "Elephants.Dream" in t["name"]]
        if hashes:
            q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hashes), "deleteFiles": "true"})

    def card():
        return next((c for c in jf.get("/DownloadProgress/Items?watch=true")["Items"] if c["Key"] == f"movie:{ELEPHANTS}"), None)

    out = []
    for _ in range(n):
        forget()
        wait_for(lambda: card() is None or None, "card gone", timeout=90, interval=1)
        movie = r.get("/api/v3/movie/lookup/tmdb", params={"tmdbId": ELEPHANTS})
        movie.update({"qualityProfileId": 1, "rootFolderPath": "/media/movies", "monitored": True,
                      "minimumAvailability": "released", "addOptions": {"searchForMovie": False}})
        added = r.post("/api/v3/movie", movie)
        grab(r, added["id"], "torrent")
        wait_for(lambda: (c := card()) and c["Step"] == "Ready", "ready card", timeout=300, interval=0.1)
        t_ready = time.time()
        imported = next(h for h in r.get("/api/v3/history/movie", params={"movieId": added["id"]})
                        if h["eventType"] == "downloadFolderImported")
        t_import = datetime.fromisoformat(imported["date"].replace("Z", "+00:00")).timestamp()
        out.append(round(t_ready - t_import, 2))
    forget()
    return out


def step_samples(n: int = 10) -> list[float]:
    env = load_env()
    jf, s = jellyfin_admin(), seerr_admin()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    soon = date.today() + timedelta(days=90)
    film = next(m for m in s.get("/api/v1/discover/movies/upcoming", params={"page": 1})["results"]
                if m.get("releaseDate") and date.fromisoformat(m["releaseDate"]) > soon and not m.get("mediaInfo"))
    key = f"movie:{film['id']}"

    def card():
        return next((c for c in jf.get("/DownloadProgress/Items?watch=true")["Items"] if c["Key"] == key), None)

    def forget():
        r = radarr()
        for m in r.get("/api/v3/movie", params={"tmdbId": film["id"]}):
            r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
        media = (s.get(f"/api/v1/movie/{film['id']}").get("mediaInfo") or {}).get("id")
        if media:
            s.delete(f"/api/v1/media/{media}")

    out = []
    for _ in range(n):
        forget()
        wait_for(lambda: card() is None or None, "card gone", timeout=60, interval=0.5)
        req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": film["id"]})
        wait_for(lambda: (c := card()) and c["Step"] == "PendingApproval", "pending card", timeout=30, interval=0.2)
        s.post(f"/api/v1/request/{req['id']}/approve")
        t0 = time.time()
        wait_for(lambda: (c := card()) and c["Step"] != "PendingApproval", "approved card", timeout=60, interval=0.1)
        out.append(round(time.time() - t0, 2))
    forget()
    return out


def main() -> int:
    only = sys.argv[1] if len(sys.argv) > 1 else "all"
    prog = progress_samples() if only in ("all", "sab") else []
    torrent = qbit_samples() if only in ("all", "qbit") else []
    steps = step_samples() if only in ("all", "steps") else []
    ready = ready_samples() if only in ("all", "ready") else []
    result = {
        "progress_seconds": prog, "progress_median": statistics.median(prog) if prog else None,
        "qbit_seconds": torrent, "qbit_median": statistics.median(torrent) if torrent else None,
        "ready_seconds": ready, "ready_median": statistics.median(ready) if ready else None,
        "step_seconds": steps, "step_median": statistics.median(steps) if steps else None,
    }
    (ROOT / "test/e2e/out/latency.json").write_text(json.dumps(result, indent=2))
    print(json.dumps(result))
    ok = all(v is None or v <= limit for v, limit in ((result["progress_median"], 2), (result["qbit_median"], 2), (result["step_median"], 5), (result["ready_median"], 5)))
    ok = ok and bool(prog or torrent or steps or ready)
    print("PASS" if ok else "FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
