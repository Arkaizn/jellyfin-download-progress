"""Aborting library scans from the Downloads page on the TEST stack.

  1. Movies is scanned from the plugin and aborted while it runs: Jellyfin showed a percent, and afterwards
     Jellyfin itself (/Library/VirtualFolders) reports the library idle again; the plugin says "aborted".
  2. A second scan of Movies afterwards runs to its end (a new film folder is found by it).
  3. Movies and Shows are started: Shows waits (one at a time). Aborting Shows takes it out; it never starts.
  4. An abort that comes too late (nothing scanning) changes nothing and is no error.
  5. A refresh started in Jellyfin's own menu cannot be aborted: no CanAbort, an abort does nothing.
  6. Jellyfin's scan of all libraries: marked FullScan, no CanAbort; "StopFull" cancels the scheduled task.
  7. A normal user may not abort.

A scan of the unchanged test library is over in a few seconds, too short to abort reliably. So the scan that
gets aborted has real work: 60 new film folders (hard links to one test file), each of which Jellyfin has to
probe. The second scan then has to finish what the aborted one left.
Only for the throwaway test stack. Usage: python3 -I test/e2e/library_scan_abort.py
"""
from __future__ import annotations

import os
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import HttpError, jellyfin_admin, jellyfin_login, load_env, wait_for  # noqa: E402

MEDIA = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "movies"
SOURCE = MEDIA / "Tears of Steel (2012)" / "Tears.of.Steel.2012.1080p.WEB-DL.x264-JDPTEST.mkv"
COUNT = 60
NAMES = [f"Abort Test Reel {i:02d} (2002)" for i in range(1, COUNT + 1)]
API = "/DownloadProgress/Admin/Libraries"


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    alice = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def ours(name: str) -> dict:
        return next(x for x in jf.get(f"{API}/Scans") if x["Name"] == name)

    def jellyfin(name: str) -> dict:
        """The library as Jellyfin itself reports it."""
        return next(x for x in jf.get("/Library/VirtualFolders") if x["Name"] == name)

    def idle_everywhere() -> bool:
        return all(x.get("RefreshStatus") == "Idle" for x in jf.get("/Library/VirtualFolders")) and not any(x["Scanning"] for x in jf.get(f"{API}/Scans"))

    def full_scan_task() -> dict:
        return next(t for t in jf.get("/ScheduledTasks") if t["Key"] == "RefreshLibrary")

    def in_jellyfin() -> int:
        return jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Movie", "SearchTerm": "Abort Test Reel", "Limit": 0})["TotalRecordCount"]

    def remove_folders() -> None:
        for name in NAMES:
            shutil.rmtree(MEDIA / name, ignore_errors=True)

    wait_for(idle_everywhere, "everything idle before the test", timeout=600, interval=2)
    movies, shows = ours("Movies")["Id"], ours("Shows")["Id"]
    remove_folders()
    check(in_jellyfin() == 0, "no test films in Jellyfin before the test")
    for name in NAMES:
        (MEDIA / name).mkdir()
        os.link(SOURCE, MEDIA / name / f"{name}.mkv")

    # ---- 1. abort a running scan (it has 60 new films to probe)
    started = next(x for x in jf.post(f"{API}/Scan", {"Id": movies}) if x["Id"] == movies)
    check(started["Scanning"] and started["CanAbort"], "Movies: scanning and abortable right after the start")
    seen: list[float] = []
    t0 = time.time()
    mine = started
    while time.time() - t0 < 120 and (len(seen) < 3 or mine.get("Percent") is None):
        j = jellyfin("Movies")
        if j.get("RefreshStatus") == "Active" and j.get("RefreshProgress") is not None:
            seen.append(j["RefreshProgress"])
        mine = ours("Movies")
        time.sleep(0.4)
    check(len(seen) >= 3, f"Jellyfin itself reports Movies as Active with a percent while it runs: {[round(p, 1) for p in seen]}")
    check(mine["Scanning"] and mine["CanAbort"] and mine.get("Percent") is not None, f"the plugin shows the percent and CanAbort ({mine.get('Percent')})")
    t1 = time.time()
    after = next(x for x in jf.post(f"{API}/Scan/Cancel", {"Id": movies}) if x["Id"] == movies)
    check(not after["CanAbort"], f"after the abort no second abort is offered (Scanning={after['Scanning']}, Aborting={after['Aborting']}, Aborted={after['Aborted']})")
    stopped = wait_for(lambda: jellyfin("Movies").get("RefreshStatus") == "Idle" and jellyfin("Movies").get("RefreshProgress") is None, "Movies idle in Jellyfin", timeout=60, interval=0.3)
    took = time.time() - t1
    check(bool(stopped), f"Jellyfin reports Movies idle again, no percent left, {took:.1f} s after the abort (scan had run {t1 - t0:.0f} s)")
    wait_for(lambda: not ours("Movies")["Scanning"], "the plugin's scan ended", timeout=60, interval=0.2)
    mine = ours("Movies")
    check(mine["Aborted"] and not mine["CanAbort"], f"the plugin: not scanning, aborted, {time.time() - t1:.1f} s after the abort")
    time.sleep(5)
    check(jellyfin("Movies").get("RefreshStatus") == "Idle" and not ours("Movies")["Scanning"], "still idle 5 s later (nothing hangs as Active)")
    found = in_jellyfin()
    check(found < COUNT, f"the aborted scan did not finish: {found} of {COUNT} new films in Jellyfin")

    # ---- 2. a second scan afterwards runs to its end
    try:
        again = next(x for x in jf.post(f"{API}/Scan", {"Id": movies}) if x["Id"] == movies)
        check(again["Scanning"] and again["CanAbort"] and not again["Aborted"], "second scan of Movies starts")
        t2 = time.time()
        wait_for(lambda: not ours("Movies")["Scanning"], "second scan done", timeout=900, interval=1)
        mine = ours("Movies")
        check(not mine["Scanning"] and not mine["Aborted"], f"second scan ended by itself after {time.time() - t2:.0f} s, not as aborted")
        check(bool(wait_for(lambda: in_jellyfin() == COUNT, "all new films indexed", timeout=60, interval=2)), f"the second scan ran to its end: all {COUNT} new films are in Jellyfin")
        check(jellyfin("Movies").get("RefreshStatus") == "Idle", "Movies idle in Jellyfin after the second scan")

        # ---- 3. abort a waiting scan: it never starts
        jf.post(f"{API}/Scan", {"Id": movies})
        both = jf.post(f"{API}/Scan", {"Id": shows})
        s = next(x for x in both if x["Id"] == shows)
        check(s["Scanning"] and s["Queued"] and s["CanAbort"], f"Shows waits behind Movies (Queued={s['Queued']})")
        check(jellyfin("Shows").get("RefreshStatus") == "Idle", "Jellyfin does not scan Shows while it waits")
        s = next(x for x in jf.post(f"{API}/Scan/Cancel", {"Id": shows}) if x["Id"] == shows)
        check(not s["Scanning"] and s["Aborted"], "aborting the waiting Shows scan takes it out at once")
        check(ours("Movies")["Scanning"] and ours("Movies")["CanAbort"], "Movies keeps running")
        shows_active = False
        while ours("Movies")["Scanning"]:
            shows_active = shows_active or jellyfin("Shows").get("RefreshStatus") != "Idle" or ours("Shows")["Scanning"]
            time.sleep(0.5)
        for _ in range(10):  # and not after Movies either
            shows_active = shows_active or jellyfin("Shows").get("RefreshStatus") != "Idle" or ours("Shows")["Scanning"]
            time.sleep(0.5)
        check(not shows_active, "Shows never started, during Movies' scan and after it")
        check(not ours("Movies")["Aborted"], "Movies ended as done")

        # ---- 4. an abort that comes too late
        late = jf.post(f"{API}/Scan/Cancel", {"Id": movies})
        m = next(x for x in late if x["Id"] == movies)
        check(not m["Scanning"] and not m["Aborted"], "an abort with nothing scanning: no error, nothing changes (still 'done')")
    finally:
        remove_folders()

    # ---- 5. a refresh started in Jellyfin's own menu
    jf.post(f"/Items/{movies}/Refresh", None, params={"Recursive": "true", "MetadataRefreshMode": "Default", "ImageRefreshMode": "Default"})
    theirs = wait_for(lambda: (x := ours("Movies"))["Scanning"] and x, "Movies scanning (started in Jellyfin)", timeout=30, interval=0.3)
    check(bool(theirs) and not theirs["CanAbort"] and not theirs["FullScan"], f"started in Jellyfin: scanning, no CanAbort ({theirs})")
    x = next(x for x in jf.post(f"{API}/Scan/Cancel", {"Id": movies}) if x["Id"] == movies)
    check(x["Scanning"] and not x["Aborting"] and not x["CanAbort"], "an abort does nothing to it: it keeps scanning")
    wait_for(idle_everywhere, "Jellyfin's own refresh done", timeout=900, interval=2)
    check(not ours("Movies")["Aborted"], "and it does not end as aborted")
    # Shows was aborted in step 3; a later scan of it by Jellyfin must not end as "aborted"
    check(ours("Shows")["Aborted"], "Shows still counts as aborted from step 3")
    jf.post(f"/Items/{shows}/Refresh", None, params={"Recursive": "true", "MetadataRefreshMode": "Default", "ImageRefreshMode": "Default"})
    wait_for(lambda: ours("Shows")["Scanning"], "Shows scanning (started in Jellyfin)", timeout=30, interval=0.2)
    wait_for(idle_everywhere, "Jellyfin's refresh of Shows done", timeout=300, interval=1)
    check(not ours("Shows")["Aborted"], "after Jellyfin scanned Shows itself it no longer counts as aborted")
    check(bool(wait_for(lambda: in_jellyfin() == 0, "test films gone", timeout=60, interval=2)), "the test films left Jellyfin again")

    # ---- 6. Jellyfin's scan of all libraries
    jf.post("/Library/Refresh")
    full = wait_for(lambda: [x for x in jf.get(f"{API}/Scans") if x["FullScan"]], "a library scanned by the full scan", timeout=60, interval=0.3)
    check(bool(full) and not any(x["CanAbort"] for x in full), f"full scan: {[x['Name'] for x in full or []]} marked FullScan, none abortable")
    check(full_scan_task()["State"] == "Running", "Jellyfin's scan task is running")
    jf.post(f"{API}/Scan/StopFull", {})
    check(bool(wait_for(lambda: full_scan_task()["State"] == "Idle", "scan task idle", timeout=60, interval=0.5)), "StopFull: Jellyfin's scan task stops")
    check(full_scan_task().get("LastExecutionResult", {}).get("Status") in ("Cancelled", "Aborted"), f"the task ended as cancelled ({full_scan_task().get('LastExecutionResult', {}).get('Status')})")
    check(bool(wait_for(idle_everywhere, "all idle", timeout=60, interval=1)), "every library idle again after StopFull")
    jf.post(f"{API}/Scan/StopFull", {})  # nothing running: no error

    # ---- 7. normal users
    for path in (f"{API}/Scan/Cancel", f"{API}/Scan/StopFull"):
        try:
            alice.post(path, {"Id": movies})
            check(False, f"normal user refused: {path}")
        except HttpError as e:
            check(e.status in (401, 403), f"normal user refused: {path} ({e.status})")

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
