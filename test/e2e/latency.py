"""Latency on the TEST stack, for docs/latency.md (spec: Speed).

  progress  SABnzbd's own percentage -> the bar on the Downloads page in a headless browser (alice), 10 samples.
            SABnzbd is polled every 0.1 s, the bar every 50 ms, both on this machine's clock.
  steps     Seerr approval (API call returns) -> the card leaves "pending approval" in the plugin's response,
            10 samples, with an unreleased film so nothing downloads.

Usage: python3 -I test/e2e/latency.py   (prints medians and writes test/e2e/out/latency.json)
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
from stack import jellyfin_admin, load_env, sab, seerr_admin, seerr_login, wait_for  # noqa: E402

TEARS = "movie:133701"


def progress_samples(n: int = 10) -> list[float]:
    subprocess.run([sys.executable, "-I", str(ROOT / "test/e2e/stage_look.py"), "400K"], check=True, cwd=ROOT, capture_output=True)
    lines: list[str] = []
    proc = subprocess.Popen([str(ROOT / "scripts/browser.sh"), "latency_bar.mjs", TEARS, "240"],
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    threading.Thread(target=lambda: [lines.append(x.strip()) for x in proc.stdout], daemon=True).start()
    wait_for(lambda: "READY" in lines, "browser on the Downloads page", timeout=120, interval=0.5)
    sab_changes: list[tuple[float, int]] = []
    last = None
    t_end = time.time() + 200
    while time.time() < t_end and len(sab_changes) < n + 2:
        slot = next((s for s in sab("queue")["queue"]["slots"] if "Tears.of.Steel" in s["filename"]), None)
        if slot:
            p = int(slot["percentage"])
            if p != last:
                if last is not None:
                    sab_changes.append((time.time(), p))
                last = p
        time.sleep(0.1)
    time.sleep(5)
    proc.kill()
    bars = [json.loads(x) for x in lines if x.startswith("{")]
    out = []
    for t_s, p in sab_changes[:n]:
        t_b = next((b["t"] for b in bars if b["t"] >= t_s - 0.05 and b["w"] >= p), None)
        if t_b is not None:
            out.append(round(max(0.0, t_b - t_s), 2))
    subprocess.run([sys.executable, "-I", str(ROOT / "test/e2e/stage_look.py"), "off"], cwd=ROOT, capture_output=True)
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
        from stack import radarr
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
    prog = progress_samples()
    steps = step_samples()
    result = {
        "progress_seconds": prog, "progress_median": statistics.median(prog) if prog else None,
        "step_seconds": steps, "step_median": statistics.median(steps) if steps else None,
    }
    (ROOT / "test/e2e/out/latency.json").write_text(json.dumps(result, indent=2))
    print(json.dumps(result))
    ok = prog and result["progress_median"] <= 2 and steps and result["step_median"] <= 5
    print("PASS" if ok else "FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
