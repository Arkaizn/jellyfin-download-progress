"""OQ2: a placeholder for a new show, in the hidden-ID variant that won the film spike.

Request season 1 of a show as a normal user, approve it, put a series placeholder (one season, one
placeholder episode) into a second path of the Shows library, import real episodes through Sonarr,
check for merging or duplicates while both exist, delete the placeholder, check Seerr.

Usage: python3 -I test/spike/show_spike.py [tmdb_id]   (default: Pioneer One, CC-licensed)
Writes test/spike/out/show-<tmdb>.json
"""
from __future__ import annotations

import html
import json
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from spike_lib import (  # noqa: E402
    CLIP, MEDIA, catcher_events, fetch_poster, gen_film, host_path, jellyfin_admin, jf_add_path,
    jf_find, jf_library_id, jf_scan_all_and_wait, load_env, log, seerr_admin, seerr_login,
    seerr_run_job, seerr_scans, seerr_status, sonarr, wait_for,
)

ROOT = "/data/placeholders/shows"


def nfo_show(title: str, year: int, plot: str) -> str:
    return ("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n<tvshow>\n"
            f"  <title>{html.escape(title)}</title>\n  <year>{year}</year>\n"
            f"  <plot>{html.escape(plot)}</plot>\n  <lockdata>true</lockdata>\n</tvshow>\n")


def nfo_episode(season: int, episode: int) -> str:
    return ("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"yes\"?>\n<episodedetails>\n"
            "  <title>Not ready yet</title>\n"
            f"  <season>{season}</season>\n  <episode>{episode}</episode>\n"
            "  <lockdata>true</lockdata>\n</episodedetails>\n")


def refresh_library(jf, lib_id: str) -> None:
    jf.post(f"/Items/{lib_id}/Refresh", params={"Recursive": "true", "MetadataRefreshMode": "Default",
                                                "ImageRefreshMode": "Default"})


def series_items(jf, title: str, lib_id: str) -> list[dict]:
    out = []
    for s in jf_find(jf, title, lib_id, item_type="Series"):
        eps = jf.get(f"/Shows/{s['Id']}/Episodes", params={"userId": jf.user_id, "Fields": "Path"})["Items"]
        out.append({"id": s["Id"], "path": s.get("Path"), "provider_ids": s.get("ProviderIds"),
                    "episodes": [(e.get("ParentIndexNumber"), e.get("IndexNumber"), e.get("Path")) for e in eps]})
    return out


def available_events(tmdb: int) -> int:
    return sum(1 for e in catcher_events("MEDIA_AVAILABLE")
               if str((e.get("media") or {}).get("tmdbId")) == str(tmdb))


def main() -> None:
    tmdb = int(sys.argv[1]) if len(sys.argv) > 1 else 33050
    env = load_env()
    jf = jellyfin_admin()
    admin = seerr_admin()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    so = sonarr()
    result: dict = {"tmdb": tmdb, "steps": {}}
    steps = result["steps"]

    details = admin.get(f"/api/v1/tv/{tmdb}")
    title, year = details["name"], int(details["firstAirDate"][:4])
    tvdb = details["externalIds"]["tvdbId"]
    log(f"show: {title} ({year}) tmdb {tmdb} tvdb {tvdb}")

    existing = (details.get("mediaInfo") or {}).get("requests") or []
    req = existing[0] if existing else alice.post("/api/v1/request",
                                                  {"mediaType": "tv", "mediaId": tmdb, "seasons": [1]})
    if req.get("status") != 2:
        admin.post(f"/api/v1/request/{req['id']}/approve")
    series = wait_for(lambda: next(iter(so.get("/api/v3/series", params={"tvdbId": tvdb})), None),
                      "series in Sonarr", timeout=60)
    steps["approved_status"] = seerr_status(admin, "tv", tmdb)

    (MEDIA / "placeholders" / "shows").mkdir(parents=True, exist_ok=True)
    if jf_add_path(jf, "Shows", ROOT):
        jf_scan_all_and_wait(jf)
    lib = jf_library_id(jf, "Shows")

    folder = f"{title} ({year})"
    d = host_path(f"{ROOT}/{folder}")
    (d / "Season 01").mkdir(parents=True, exist_ok=True)
    (d / "tvshow.nfo").write_text(nfo_show(title, year, details.get("overview", "")))
    if details.get("posterPath"):
        fetch_poster(f"https://image.tmdb.org/t/p/w500{details['posterPath']}", d / "poster.jpg")
    ep = f"{title} S01E01"
    shutil.copy(CLIP, d / "Season 01" / f"{ep}.mp4")
    (d / "Season 01" / f"{ep}.nfo").write_text(nfo_episode(1, 1))
    (d / ".jdp-placeholder").write_text(json.dumps({"spike": True, "tmdb": tmdb}))

    t0 = time.time()
    refresh_library(jf, lib)
    wait_for(lambda: any((s["path"] or "").startswith(ROOT) and s["episodes"] for s in series_items(jf, title, lib)),
             "series placeholder", timeout=180, interval=0.5)
    steps["placeholder_visible_after_s"] = round(time.time() - t0, 1)
    time.sleep(5)
    steps["placeholder_series"] = series_items(jf, title, lib)
    ph = next(s for s in steps["placeholder_series"] if (s["path"] or "").startswith(ROOT))
    full = jf.get(f"/Users/{jf.user_id}/Items/{ph['id']}")
    steps["placeholder_has_poster"] = "Primary" in (full.get("ImageTags") or {})
    seerr_scans(admin)
    steps["seerr_status_with_placeholder"] = seerr_status(admin, "tv", tmdb)
    steps["available_events_with_placeholder"] = available_events(tmdb)
    log(f"placeholder visible, ids {ph['provider_ids']}; Seerr {steps['seerr_status_with_placeholder']}")

    # Real episodes through Sonarr.
    rel = f"{title.replace(' ', '.')}.S01.720p.WEB-DL.x264-JDPTEST"
    dl = f"/data/downloads/{rel}"
    for e in (1, 2):
        gen_film(host_path(dl) / f"{title.replace(' ', '.')}.S01E0{e}.720p.WEB-DL.x264-JDPTEST.mkv", 25,
                 f"{title} S01E0{e}")
    cands = so.get("/api/v3/manualimport", params={"folder": dl, "filterExistingFiles": "true"})
    files = []
    for c in cands:
        if c.get("rejections"):
            log(f"sonarr rejections {c['path']}: {c['rejections']}")
        files.append({"path": c["path"], "seriesId": series["id"],
                      "episodeIds": [e["id"] for e in c.get("episodes", [])],
                      "quality": c["quality"], "languages": c.get("languages") or [{"id": 1, "name": "English"}],
                      "releaseGroup": c.get("releaseGroup") or "", "indexerFlags": 0, "downloadId": ""})
    cmd = so.post("/api/v3/command", {"name": "ManualImport", "files": files, "importMode": "move"})
    wait_for(lambda: so.get(f"/api/v3/command/{cmd['id']}")["status"] == "completed", "Sonarr import", timeout=120)
    real_path = so.get(f"/api/v3/series/{series['id']}")["path"]
    steps["sonarr_series_path"] = real_path

    refresh_library(jf, lib)
    wait_for(lambda: any(not (s["path"] or "").startswith(ROOT) and s["episodes"]
                         for s in series_items(jf, title, lib)), "real series", timeout=180, interval=0.5)
    time.sleep(8)
    steps["overlap_series"] = series_items(jf, title, lib)
    seerr_run_job(admin, "sonarr-scan")
    seerr_scans(admin)
    steps["seerr_status_during_overlap"] = seerr_status(admin, "tv", tmdb)
    log(f"overlap: {len(steps['overlap_series'])} series entries; Seerr {steps['seerr_status_during_overlap']}")

    shutil.rmtree(d)
    refresh_library(jf, lib)
    wait_for(lambda: not any((s["path"] or "").startswith(ROOT) for s in series_items(jf, title, lib)),
             "placeholder series gone", timeout=180, interval=0.5)
    seerr_scans(admin)
    seerr_run_job(admin, "availability-sync", timeout=600)
    steps["series_after_cleanup"] = series_items(jf, title, lib)
    steps["seerr_status_final"] = seerr_status(admin, "tv", tmdb)
    steps["available_events_total"] = available_events(tmdb)
    log(f"final: Seerr {steps['seerr_status_final']}, events {steps['available_events_total']}, "
        f"series left {len(steps['series_after_cleanup'])}")

    out = Path(__file__).resolve().parent / "out"
    out.mkdir(exist_ok=True)
    (out / f"show-{tmdb}.json").write_text(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
