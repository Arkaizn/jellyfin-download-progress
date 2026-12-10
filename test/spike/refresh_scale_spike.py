"""Measure the plugin's in-process folder refresh on a library with thousands of titles.

1. Fill /data/movies with N dummy films (locked NFO, no internet lookups) and scan once.
2. A new placeholder folder, then a new "imported" film folder: trigger the plugin's
   "Refresh download and placeholder folders" task and time until each item is visible.
3. Delete both and time until they are gone.
4. Repeat the placeholder case with realtime monitoring switched on.

Usage: python3 -I test/spike/refresh_scale_spike.py [N]
Writes test/spike/out/refresh-scale.json
"""
from __future__ import annotations

import json
import os
import re
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from spike_lib import (  # noqa: E402
    CLIP, MEDIA, jellyfin_admin, jf_add_path, jf_find, jf_library_id, jf_log_since, jf_log_tail_marker,
    jf_scan_all_and_wait, log, nfo_movie, wait_for,
)

TASK_KEY = "DownloadProgressRefreshFolders"


def dummy_films(n: int) -> None:
    root = MEDIA / "movies"
    for i in range(n):
        name = f"JDP Dummy {i:04d} (1990)"
        d = root / name
        if d.exists():
            continue
        d.mkdir(parents=True)
        os.link(CLIP, d / f"{name}.mp4") if CLIP.stat().st_dev == d.stat().st_dev else shutil.copy(CLIP, d / f"{name}.mp4")
        (d / f"{name}.nfo").write_text(nfo_movie(name[:-7], 1990, "Dummy film for refresh timing.", None, lock=True))


def make(folder: Path, title: str, year: int) -> None:
    folder.mkdir(parents=True, exist_ok=True)
    shutil.copy(CLIP, folder / f"{title} ({year}).mp4")
    (folder / f"{title} ({year}).nfo").write_text(nfo_movie(title, year, "Refresh timing.", None, lock=True))


def task_state(jf) -> dict:
    return next(t for t in jf.get("/ScheduledTasks") if t["Key"] == TASK_KEY)


def run_task(jf) -> None:
    wait_for(lambda: task_state(jf)["State"] == "Idle", "refresh task idle", timeout=120, interval=0.2)
    jf.post(f"/ScheduledTasks/Running/{task_state(jf)['Id']}")


def timed(jf, lib: str, title: str, present: bool) -> float:
    t0 = time.time()
    run_task(jf)
    wait_for(lambda: bool(jf_find(jf, title, lib)) == present, f"{title} {'visible' if present else 'gone'}",
             timeout=300, interval=0.2)
    return round(time.time() - t0, 2)


def refresh_lines(marker) -> list[str]:
    return [re.sub(r"^\S+ \S+ \S+ ", "", l)[:200] for l in jf_log_since(marker).splitlines()
            if "Folder refresh" in l or "Refreshed /" in l or "Scan Media Library" in l]


def main() -> None:
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 3000
    jf = jellyfin_admin()
    lib = jf_library_id(jf, "Movies")
    result: dict = {"dummy_films": n}

    jf_add_path(jf, "Movies", "/data/placeholders/movies")
    dummy_films(n)
    count = jf.get("/Items", params={"ParentId": lib, "Recursive": "true", "IncludeItemTypes": "Movie",
                                     "Limit": 0, "userId": jf.user_id})["TotalRecordCount"]
    if count < n:
        t0 = time.time()
        jf_scan_all_and_wait(jf, timeout=1800)
        result["initial_full_scan_s"] = round(time.time() - t0, 1)
    count = jf.get("/Items", params={"ParentId": lib, "Recursive": "true", "IncludeItemTypes": "Movie",
                                     "Limit": 0, "userId": jf.user_id})["TotalRecordCount"]
    result["movies_in_library"] = count
    log(f"{count} films indexed, full scan {result.get('initial_full_scan_s', 'skipped')} s")

    ph = MEDIA / "placeholders" / "movies" / "JDP Scale Placeholder (2001)"
    real = MEDIA / "movies" / "JDP Scale Import (2002)"
    for label, folder, title, year in (("placeholder", ph, "JDP Scale Placeholder", 2001),
                                       ("import", real, "JDP Scale Import", 2002)):
        make(folder, title, year)
        marker = jf_log_tail_marker()
        result[f"{label}_visible_s"] = timed(jf, lib, title, True)
        result[f"{label}_log"] = refresh_lines(marker)
        log(f"{label}: visible after {result[f'{label}_visible_s']} s")

    shutil.rmtree(ph)
    shutil.rmtree(real)
    marker = jf_log_tail_marker()
    result["delete_gone_s"] = timed(jf, lib, "JDP Scale", False)
    result["delete_log"] = refresh_lines(marker)
    log(f"deleted: gone after {result['delete_gone_s']} s")

    # Realtime monitoring on: does it race the plugin's refresh (duplicates, double work)?
    folders = {f["Name"]: f for f in jf.get("/Library/VirtualFolders")}
    opts = folders["Movies"]["LibraryOptions"]
    opts["EnableRealtimeMonitor"] = True
    jf.post("/Library/VirtualFolders/LibraryOptions", {"Id": folders["Movies"]["ItemId"], "LibraryOptions": opts})
    time.sleep(3)
    ph2 = MEDIA / "placeholders" / "movies" / "JDP Realtime Placeholder (2003)"
    make(ph2, "JDP Realtime Placeholder", 2003)
    marker = jf_log_tail_marker()
    result["realtime_on_visible_s"] = timed(jf, lib, "JDP Realtime Placeholder", True)
    time.sleep(70)  # let the realtime monitor fire as well (LibraryMonitorDelay 60 s)
    result["realtime_on_items_after_70s"] = len(jf_find(jf, "JDP Realtime Placeholder", lib))
    result["realtime_on_log"] = [l for l in jf_log_since(marker).splitlines()
                                 if "Realtime" in l or "will be refreshed" in l or "Refreshed /" in l][:10]
    shutil.rmtree(ph2)
    result["realtime_on_delete_gone_s"] = timed(jf, lib, "JDP Realtime Placeholder", False)
    opts["EnableRealtimeMonitor"] = False
    jf.post("/Library/VirtualFolders/LibraryOptions", {"Id": folders["Movies"]["ItemId"], "LibraryOptions": opts})
    log(json.dumps({k: v for k, v in result.items() if not k.endswith("log")}))

    out = Path(__file__).resolve().parent / "out"
    out.mkdir(exist_ok=True)
    (out / "refresh-scale.json").write_text(json.dumps(result, indent=1))


if __name__ == "__main__":
    main()
