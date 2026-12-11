"""Spec (Speed): with no active downloads the plugin sends no requests to the download clients or the arr apps,
whether or not someone has a progress view open (the home row counts as one).

Waits until nothing is downloading or waiting for Jellyfin, then measures the plugin's own request counters
(GET /DownloadProgress/Admin/Diagnostics) over two windows:
  A. nobody watching;
  B. alice sits on the home page with the "On its way" row in view (headless browser).
The 30-minute idle safety read of the arr apps may fall into a window; it is reported, and the window is
measured once more.

Usage: python3 -I test/e2e/idle_requests.py [window_seconds]   (default 150)
"""
from __future__ import annotations

import subprocess
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import jellyfin_admin, wait_for  # noqa: E402

WINDOW = int(sys.argv[1]) if len(sys.argv) > 1 else 150
CLIENTS = ("Sabnzbd", "QBittorrent")
MOVING = {"Grabbed", "Downloading", "Paused", "Verifying", "Repairing", "Unpacking", "Importing"}


def main() -> int:
    jf = jellyfin_admin()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def quiet() -> bool:
        cards = jf.get("/DownloadProgress/Items?watch=false")["Items"]
        for c in cards:
            if c["Step"] in MOVING and c.get("Attention") not in ("DownloadFailed", "ImportBlocked"):
                return False
            if c["Step"] == "WaitingForJellyfin" or any(e["State"] in ("importing", "downloading", "unpacking", "verifying") for e in c.get("Episodes") or []):
                return False
        return True

    wait_for(quiet, "no active download and nothing waiting for Jellyfin", timeout=1800, interval=10)
    # let viewers from earlier runs expire and a running full read finish
    time.sleep(70)

    def counts() -> dict[str, int]:
        return jf.get("/DownloadProgress/Admin/Diagnostics")["Requests"]

    def window(label: str, browser: bool) -> dict[str, int]:
        before = counts()
        proc = None
        if browser:
            proc = subprocess.Popen([str(ROOT / "scripts" / "browser.sh"), "sit_home.mjs", str(WINDOW)],
                                    stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
            out = proc.communicate(timeout=WINDOW + 180)[0]
            print("   " + "\n   ".join(line for line in out.splitlines() if "home row" in line or "client calls" in line))
        else:
            time.sleep(WINDOW)
        after = counts()
        delta = {k: after[k] - before.get(k, 0) for k in after}
        print(f"   {label}: requests in {WINDOW} s: {delta}")
        return delta

    for label, browser in (("A nobody watching", False), ("B home row open", True)):
        delta = window(label, browser)
        arr = {k: v for k, v in delta.items() if k not in CLIENTS and v}
        if arr:
            print(f"   arr/Seerr reads {arr}: probably the 30-minute safety read; measuring once more")
            delta = window(label + " (again)", browser)
            arr = {k: v for k, v in delta.items() if k not in CLIENTS and v}
        check(all(delta.get(c, 0) == 0 for c in CLIENTS), f"{label}: no requests to download clients")
        check(not arr, f"{label}: no requests to Radarr, Sonarr or Seerr")

    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
