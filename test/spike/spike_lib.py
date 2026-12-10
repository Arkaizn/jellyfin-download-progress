"""Helpers for the placeholder spike (docs/research/002-placeholder-spike.md)."""
from __future__ import annotations

import html
import shutil
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "test" / "stack" / "lib"))

from stack import (  # noqa: E402,F401
    DATA_DIR, catcher, jellyfin_admin, load_env, radarr, seerr_admin, seerr_login, sonarr, wait_for,
)

CLIP = REPO / "src" / "Jellyfin.Plugin.DownloadProgress" / "Assets" / "not-ready.mp4"
GEN_FILM = REPO / "test" / "stack" / "media" / "gen-film.sh"
MEDIA = DATA_DIR / "media"          # host path; inside containers this is /data
CONTAINER_MEDIA = "/data"

# Seerr MediaStatus enum
MEDIA_STATUS = {1: "UNKNOWN", 2: "PENDING", 3: "PROCESSING", 4: "PARTIALLY_AVAILABLE", 5: "AVAILABLE",
                6: "BLOCKLISTED", 7: "DELETED"}


def log(msg: str) -> None:
    print(f"[spike {time.strftime('%H:%M:%S')}] {msg}", flush=True)


def host_path(container_path: str) -> Path:
    assert container_path.startswith(CONTAINER_MEDIA + "/")
    return MEDIA / container_path[len(CONTAINER_MEDIA) + 1:]


def fetch_poster(url: str, dest: Path) -> None:
    req = urllib.request.Request(url, headers={"User-Agent": "jdp-test"})
    with urllib.request.urlopen(req, timeout=30) as r, open(dest, "wb") as f:
        shutil.copyfileobj(r, f)


def nfo_movie(title: str, year: int, plot: str, tmdb: int | None, lock: bool) -> str:
    parts = ["<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>", "<movie>",
             f"  <title>{html.escape(title)}</title>", f"  <year>{year}</year>",
             f"  <plot>{html.escape(plot)}</plot>"]
    if tmdb:
        parts.append(f"  <uniqueid type=\"tmdb\" default=\"true\">{tmdb}</uniqueid>")
        parts.append(f"  <tmdbid>{tmdb}</tmdbid>")
    if lock:
        parts.append("  <lockdata>true</lockdata>")
    parts.append("</movie>")
    return "\n".join(parts) + "\n"


def seerr_movie(s, tmdb: int) -> dict:
    return s.get(f"/api/v1/movie/{tmdb}")


def seerr_status(s, kind: str, tmdb: int) -> str:
    info = s.get(f"/api/v1/{kind}/{tmdb}").get("mediaInfo") or {}
    return MEDIA_STATUS.get(info.get("status"), "NONE")


def seerr_run_job(s, job_id: str, timeout: float = 300) -> None:
    s.post(f"/api/v1/settings/jobs/{job_id}/run")
    time.sleep(2)

    def done():
        jobs = {j["id"]: j for j in s.get("/api/v1/settings/jobs")}
        return not jobs[job_id]["running"]

    wait_for(done, f"Seerr job {job_id}", timeout=timeout, interval=2)


def seerr_scans(s) -> None:
    seerr_run_job(s, "jellyfin-recently-added-scan")
    seerr_run_job(s, "jellyfin-full-scan")


def catcher_events(kind: str | None = None) -> list[dict]:
    import json
    out = []
    for r in catcher().get("/_requests"):
        if r["path"] != "/seerr" or not r["body"]:
            continue
        try:
            body = json.loads(r["body"])
        except ValueError:
            continue
        if kind is None or body.get("notification_type") == kind:
            out.append(body)
    return out


def jf_find(jf, term: str, parent_id: str | None = None, item_type: str = "Movie") -> list[dict]:
    params = {"searchTerm": term, "IncludeItemTypes": item_type, "Recursive": "true",
              "Fields": "ProviderIds,Path,MediaSources,ProductionYear,ParentId", "userId": jf.user_id}
    if parent_id:
        params["ParentId"] = parent_id
    return jf.get("/Items", params=params)["Items"]


def jf_library_id(jf, name: str) -> str:
    for f in jf.get("/Library/VirtualFolders"):
        if f["Name"] == name:
            return f["ItemId"]
    raise KeyError(name)


def jf_add_path(jf, library: str, path: str) -> bool:
    """Add a path to a library; returns True when it was newly added."""
    libs = {f["Name"]: f for f in jf.get("/Library/VirtualFolders")}
    if path in libs[library]["Locations"]:
        return False
    jf.post("/Library/VirtualFolders/Paths", {"Name": library, "PathInfo": {"Path": path}},
            params={"refreshLibrary": "false"})
    return True


def jf_scan_all_and_wait(jf, timeout: float = 600) -> None:
    jf.post("/Library/Refresh")
    time.sleep(2)

    def idle():
        task = next(t for t in jf.get("/ScheduledTasks") if t["Key"] == "RefreshLibrary")
        return task["State"] == "Idle"

    wait_for(idle, "library scan", timeout=timeout, interval=1)


def jf_media_updated(jf, path: str, update_type: str) -> None:
    jf.post("/Library/Media/Updated", {"Updates": [{"Path": path, "UpdateType": update_type}]})


def jf_log_tail_marker() -> tuple[Path, int]:
    logs = sorted((DATA_DIR / "jellyfin" / "config" / "log").glob("log_*.log"))
    return logs[-1], logs[-1].stat().st_size


def jf_log_since(marker: tuple[Path, int]) -> str:
    path, size = marker
    with open(path, encoding="utf-8", errors="replace") as f:
        f.seek(size)
        return f.read()


def gen_film(dest: Path, minutes: int, label: str) -> None:
    subprocess.run([str(GEN_FILM), str(dest), str(minutes), label], check=True)


def radarr_manual_import(r, folder: str, movie_id: int) -> None:
    cands = r.get("/api/v3/manualimport", params={"folder": folder, "filterExistingFiles": "true"})
    if not cands:
        raise RuntimeError(f"Radarr sees nothing to import in {folder}")
    files = []
    for c in cands:
        if c.get("rejections"):
            log(f"radarr rejections for {c['path']}: {c['rejections']}")
        files.append({"path": c["path"], "movieId": movie_id, "quality": c["quality"],
                      "languages": c.get("languages") or [{"id": 1, "name": "English"}],
                      "releaseGroup": c.get("releaseGroup") or "", "indexerFlags": 0,
                      "downloadId": ""})
    cmd = r.post("/api/v3/command", {"name": "ManualImport", "files": files, "importMode": "move"})

    def finished():
        st = r.get(f"/api/v3/command/{cmd['id']}")
        if st["status"] in ("failed", "aborted"):
            raise RuntimeError(f"ManualImport {st['status']}: {st.get('message')}")
        return st["status"] == "completed"

    wait_for(finished, "Radarr manual import", timeout=120)
