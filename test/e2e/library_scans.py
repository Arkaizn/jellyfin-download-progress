"""Library scans from the Downloads page on the TEST stack (spec 002, "Library scans").

  1. A new film folder is put into the Movies library folder (a copy of Tears of Steel under another name).
  2. POST Admin/Libraries/Scan for Movies: Scans reports Movies as scanning (with Jellyfin's percent when it has
     one), then idle again; the new film is in Jellyfin afterwards.
  3. Starting a library that is already scanning does nothing extra; a normal user may not start or read scans.
  4. The folder is removed again and Movies is scanned once more.

Only for the throwaway test stack. Usage: python3 -I test/e2e/library_scans.py
"""
from __future__ import annotations

import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import HttpError, jellyfin_admin, jellyfin_login, load_env, wait_for  # noqa: E402

MEDIA = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "movies"
SOURCE = MEDIA / "Tears of Steel (2012)" / "Tears.of.Steel.2012.1080p.WEB-DL.x264-JDPTEST.mkv"
NAME = "Scan Test Reel (2001)"


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    alice = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def scans() -> list[dict]:
        return jf.get("/DownloadProgress/Admin/Libraries/Scans")

    def movies() -> dict:
        return next(x for x in scans() if x["Name"] == "Movies")

    def in_jellyfin() -> bool:
        found = jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Movie", "SearchTerm": "Scan Test Reel"})["Items"]
        return bool(found)

    def scan_movies(label: str) -> None:
        lib = movies()
        started = jf.post("/DownloadProgress/Admin/Libraries/Scan", {"Id": lib["Id"]})
        now = next(x for x in started if x["Id"] == lib["Id"])
        check(now["Scanning"], f"{label}: Movies counts as scanning right after the start")
        seen: list[float] = []
        end = time.time() + 180
        while time.time() < end:
            x = movies()
            if x.get("Percent") is not None:
                seen.append(x["Percent"])
            if not x["Scanning"]:
                break
            time.sleep(0.5)
        check(not movies()["Scanning"], f"{label}: the scan ends")
        print(f"     percents seen: {[round(p) for p in seen][:12]}")

    names = [x["Name"] for x in scans()]
    check({"Movies", "Shows"} <= set(names), f"libraries: {names}")
    for path, body in (("/DownloadProgress/Admin/Libraries/Scans", None), ("/DownloadProgress/Admin/Libraries/Scan", {})):
        try:
            alice.post(path, body) if body is not None else alice.get(path)
            check(False, f"normal user refused: {path}")
        except HttpError as e:
            check(e.status in (401, 403), f"normal user refused: {path} ({e.status})")

    folder = MEDIA / NAME
    shutil.rmtree(folder, ignore_errors=True)
    folder.mkdir()
    shutil.copyfile(SOURCE, folder / f"{NAME}.mkv")
    try:
        check(not in_jellyfin(), "new film not in Jellyfin before the scan")
        scan_movies("with the new film")
        check(wait_for(in_jellyfin, "new film indexed", timeout=60, interval=2), "the new film is in Jellyfin after the scan")
        # a second start while scanning adds nothing (no error either)
        lib = movies()
        jf.post("/DownloadProgress/Admin/Libraries/Scan", {"Id": lib["Id"]})
        again = jf.post("/DownloadProgress/Admin/Libraries/Scan", {"Id": lib["Id"]})
        check(sum(1 for x in again if x["Scanning"]) >= 1, "starting it twice keeps one running scan")
        wait_for(lambda: not movies()["Scanning"], "second scan done", timeout=180, interval=1)
    finally:
        shutil.rmtree(folder, ignore_errors=True)
        scan_movies("after clean-up")
    check(wait_for(lambda: not in_jellyfin(), "test film gone", timeout=60, interval=2), "the test film left Jellyfin again")

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
