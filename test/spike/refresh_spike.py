"""OQ3: how fast does a new placeholder appear, and does any method trigger a full library scan?

Method A: POST /Library/Media/Updated with the new folder path (what Radarr/Sonarr's "Connect" uses).
Method C: POST /Items/{libraryId}/Refresh (the whole Movies library, the spec's fallback).
A folder-only refresh (Method B) needs the physical folder item, which Jellyfin's HTTP API does not
expose; the plugin does it in-process (ILibraryManager.FindByPath + ValidateChildren), tested there.

Usage: python3 -I test/spike/refresh_spike.py   (needs the V2 spike to have run once)
Writes test/spike/out/refresh.json
"""
from __future__ import annotations

import json
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from spike_lib import (  # noqa: E402
    CLIP, host_path, jellyfin_admin, jf_find, jf_library_id, jf_log_since, jf_log_tail_marker,
    jf_media_updated, log, nfo_movie, wait_for,
)

ROOT = "/data/placeholders/movies"
SCAN_MARKERS = ("Scan Media Library", "post-scan task", "ValidateMediaLibrary")


def make_placeholder(title: str, year: int) -> str:
    folder = f"{title} ({year})"
    container = f"{ROOT}/{folder}"
    d = host_path(container)
    d.mkdir(parents=True, exist_ok=True)
    shutil.copy(CLIP, d / f"{folder}.mp4")
    (d / f"{folder}.nfo").write_text(nfo_movie(title, year, "Refresh spike placeholder.", None, lock=True))
    return container


def time_until_visible(jf, title: str) -> float:
    movies = jf_library_id(jf, "Movies")
    t0 = time.time()
    wait_for(lambda: any((i.get("Path") or "").startswith(ROOT) for i in jf_find(jf, title, movies)),
             f"{title} visible", timeout=180, interval=0.25)
    return round(time.time() - t0, 2)


def main() -> None:
    jf = jellyfin_admin()
    result: dict = {}

    movies = jf_library_id(jf, "Movies")
    for method in ("A_media_updated", "C_library_refresh"):
        title = f"JDP Refresh Test {method[0]}"
        marker = jf_log_tail_marker()
        container = make_placeholder(title, 2001)
        t_start = time.time()
        if method.startswith("A"):
            jf_media_updated(jf, container, "Created")
        else:
            jf.post(f"/Items/{movies}/Refresh", params={
                "Recursive": "true", "MetadataRefreshMode": "Default", "ImageRefreshMode": "Default",
                "ReplaceAllMetadata": "false", "ReplaceAllImages": "false"})
        elapsed = time_until_visible(jf, title)
        time.sleep(2)
        lines = jf_log_since(marker).splitlines()
        result[method] = {
            "visible_after_s": elapsed,
            "full_scan_in_log": any(m in l for l in lines for m in SCAN_MARKERS),
            "log_lines": [l[:220] for l in lines if "Authentication" not in l and "session" not in l.lower()][:15],
        }
        log(f"{method}: visible after {elapsed} s, full scan: {result[method]['full_scan_in_log']}")

    for t in ("JDP Refresh Test A", "JDP Refresh Test C"):
        shutil.rmtree(host_path(f"{ROOT}/{t} (2001)"), ignore_errors=True)
        jf_media_updated(jf, f"{ROOT}/{t} (2001)", "Deleted")

    out = Path(__file__).resolve().parent / "out"
    out.mkdir(exist_ok=True)
    (out / "refresh.json").write_text(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
