"""Orphan test on the TEST stack (spec acceptance criterion "orphan test").

Writes three folders into the Movies placeholder path while the plugin knows nothing about them:
  1. a real placeholder the plugin lost track of (copied marker of a placeholder it wrote, then forgotten),
  2. a folder with a forged marker (no valid HMAC),
  3. a verified placeholder that also holds a file the plugin did not write.
Runs the cleanup task and checks: 1 is gone, 2 is untouched, 3 keeps the foreign file (reported, not deleted).

The verified placeholders come from the plugin itself: a request is approved, its placeholder copied aside,
then the request is removed again so the plugin forgets it.

Usage: python3 -I test/e2e/orphan_cleanup.py
"""
from __future__ import annotations

import json
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import jellyfin_admin, load_env, seerr_admin, seerr_login, radarr, wait_for  # noqa: E402

ROOT = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders" / "movies"
TMDB, TITLE = 406956, "Caminandes Llamigos"  # no release in the fake indexer: stays searching


def run_cleanup(jf) -> None:
    task = next(t for t in jf.get("/ScheduledTasks") if t["Key"] == "DownloadProgressCleanup")
    before = (task.get("LastExecutionResult") or {}).get("EndTimeUtc")
    jf.post(f"/ScheduledTasks/Running/{task['Id']}")
    wait_for(lambda: (next(t for t in jf.get("/ScheduledTasks") if t["Key"] == "DownloadProgressCleanup")
                      .get("LastExecutionResult") or {}).get("EndTimeUtc") != before or None,
             "cleanup task finished", timeout=60, interval=0.5)


def main() -> int:
    env = load_env()
    jf = jellyfin_admin()
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    # A genuine placeholder, written by the plugin, for a title that is then forgotten.
    s, r = seerr_admin(), radarr()
    for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
    media = (s.get(f"/api/v1/movie/{TMDB}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})
    s.post(f"/api/v1/request/{req['id']}/approve")
    folder = wait_for(lambda: next((p for p in ROOT.glob(f"{TITLE}*") if (p / ".jdp-placeholder").exists()), None),
                      "plugin placeholder", timeout=60, interval=0.3)
    lost = ROOT.parent / "lost-copy"
    shutil.rmtree(lost, ignore_errors=True)
    shutil.copytree(folder, lost)

    # Forget it: remove the request and the film, wait until the plugin deleted its own placeholder.
    for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
    s.delete(f"/api/v1/media/{s.get(f'/api/v1/movie/{TMDB}')['mediaInfo']['id']}")
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    from stack import JELLYFIN, Client  # noqa: E402
    hook = Client(JELLYFIN, headers={"Authorization": f"Bearer {secret}"})
    def forgotten() -> bool | None:
        hook.post("/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})
        return (not folder.exists()) or None

    wait_for(forgotten, "plugin removed its own placeholder", timeout=90, interval=3)

    # 1. orphan: the genuine placeholder put back while the plugin no longer knows it
    shutil.copytree(lost, folder)
    # 2. forged marker in a folder with a "real" film
    forged = ROOT / "Forged (2001)"
    forged.mkdir(exist_ok=True)
    (forged / "Forged (2001).mkv").write_text("real film")
    (forged / ".jdp-placeholder").write_text(json.dumps({"V": 1, "Key": "movie:1", "Mac": "AAAA"}))
    # 3. genuine placeholder plus a stranger's file
    mixed = ROOT / "Mixed (2003)"
    shutil.rmtree(mixed, ignore_errors=True)
    shutil.copytree(lost, mixed)
    shutil.rmtree(lost)
    (mixed / "keep-me.mkv").write_text("someone else's file")
    time.sleep(1)

    run_cleanup(jf)
    check(not folder.exists(), "orphaned placeholder removed")
    check((forged / "Forged (2001).mkv").exists() and (forged / ".jdp-placeholder").exists(), "forged marker: nothing touched")
    check((mixed / "keep-me.mkv").exists(), "foreign file kept")
    # The copied marker in "Mixed" names another folder, so it must not verify either: nothing deleted there.
    check(any(mixed.glob("*.mp4")), "copied marker in another folder does not verify: placeholder files kept")

    shutil.rmtree(forged)
    shutil.rmtree(mixed)
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
