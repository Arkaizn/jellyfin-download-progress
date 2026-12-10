"""Placeholder spike for films (open question 1).

Variants:
  v1  full IDs: folder "Title (Year) [tmdbid-N]", NFO with the TMDB uniqueid
  v2  hidden IDs: folder without an ID, NFO without any uniqueid and with <lockdata>, local poster

For one film per variant: request as a normal user, approve as admin, write the placeholder into a
second path of the Movies library, refresh only that folder, run Seerr's Jellyfin scans and record
whether Seerr calls the film available. Then import a real file through Radarr, look at the overlap,
delete the placeholder and record Seerr's final state.

Usage: python3 -I test/spike/movie_spike.py v1|v2 [tmdb_id]
Writes test/spike/out/movie-<variant>-<tmdb>.json
"""
from __future__ import annotations

import json
import re
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from spike_lib import (  # noqa: E402
    CLIP, MEDIA, catcher_events, fetch_poster, gen_film, host_path, jellyfin_admin, jf_add_path,
    jf_find, jf_library_id, jf_scan_all_and_wait, jf_log_since, jf_log_tail_marker, jf_media_updated, load_env, log,
    nfo_movie, radarr, radarr_manual_import, seerr_admin, seerr_login, seerr_scans, seerr_status,
    seerr_run_job, wait_for,
)

PLACEHOLDER_ROOT = "/data/placeholders/movies"
DEFAULT_TMDB = {"v1": 10378, "v2": 45745}  # Big Buck Bunny (2008), Sintel (2010)
SCAN_PATTERNS = re.compile(r"(Scan Media Library|ValidateMediaLibrary|Validating media library|"
                           r"RefreshMediaLibrary|Library scan|ScanLibrary)", re.I)


def available_events(tmdb: int) -> int:
    return sum(1 for e in catcher_events("MEDIA_AVAILABLE")
               if str((e.get("media") or {}).get("tmdbId")) == str(tmdb))


def main() -> None:
    variant = sys.argv[1]
    tmdb = int(sys.argv[2]) if len(sys.argv) > 2 else DEFAULT_TMDB[variant]
    env = load_env()
    result: dict = {"variant": variant, "tmdb": tmdb, "steps": {}}
    steps = result["steps"]

    jf = jellyfin_admin()
    admin = seerr_admin()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    r = radarr()

    details = admin.get(f"/api/v1/movie/{tmdb}")
    title, year = details["title"], int(details["releaseDate"][:4])
    result["title"] = f"{title} ({year})"
    log(f"{variant}: {title} ({year}) tmdb {tmdb}")

    # 1. Request as a normal user, approve as admin.
    existing = (admin.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("requests") or []
    if existing:
        req = existing[0]
        log(f"reusing request {req['id']}")
    else:
        req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": tmdb})
    steps["requested_status"] = seerr_status(admin, "movie", tmdb)
    if req.get("status") != 2:  # 2 = APPROVED
        admin.post(f"/api/v1/request/{req['id']}/approve")
    movie = wait_for(lambda: next(iter(r.get("/api/v3/movie", params={"tmdbId": tmdb})), None),
                     "movie in Radarr", timeout=60)
    steps["approved_status"] = seerr_status(admin, "movie", tmdb)
    steps["radarr_movie_id"] = movie["id"]
    log(f"approved; Seerr says {steps['approved_status']}, Radarr movie {movie['id']}")

    # 2. Placeholder folder as a second path of the Movies library (OQ5). Adding a path needs one
    #    library scan before Jellyfin knows the new folder; that happens once, at setup.
    (MEDIA / "placeholders" / "movies").mkdir(parents=True, exist_ok=True)
    if jf_add_path(jf, "Movies", PLACEHOLDER_ROOT):
        t0 = time.time()
        jf_scan_all_and_wait(jf)
        steps["initial_scan_after_add_path_s"] = round(time.time() - t0, 1)
    movies_lib = jf_library_id(jf, "Movies")
    locations = next(f for f in jf.get("/Library/VirtualFolders") if f["Name"] == "Movies")["Locations"]
    steps["movies_library_paths"] = locations

    if variant == "v1":
        folder_name = f"{title} ({year}) [tmdbid-{tmdb}]"
        nfo = nfo_movie(title, year, details.get("overview", ""), tmdb, lock=False)
    else:
        folder_name = f"{title} ({year})"
        nfo = nfo_movie(title, year, details.get("overview", ""), None, lock=True)
    ph_container = f"{PLACEHOLDER_ROOT}/{folder_name}"
    ph_host = host_path(ph_container)
    ph_host.mkdir(parents=True, exist_ok=True)
    shutil.copy(CLIP, ph_host / f"{folder_name}.mp4")
    (ph_host / f"{folder_name}.nfo").write_text(nfo)
    if details.get("posterPath"):
        fetch_poster(f"https://image.tmdb.org/t/p/w500{details['posterPath']}", ph_host / "poster.jpg")
    (ph_host / ".jdp-placeholder").write_text(json.dumps({"spike": True, "tmdb": tmdb}))

    # 3. Targeted refresh of just that folder (OQ3), timed.
    marker = jf_log_tail_marker()
    t0 = time.time()
    jf_media_updated(jf, ph_container, "Created")

    def placeholder_item():
        return next((i for i in jf_find(jf, title, movies_lib)
                     if (i.get("Path") or "").startswith(PLACEHOLDER_ROOT)), None)

    ph_item = wait_for(placeholder_item, "placeholder in Jellyfin", timeout=180, interval=0.5)
    steps["placeholder_visible_after_s"] = round(time.time() - t0, 1)
    time.sleep(3)
    ph_item = placeholder_item()
    full = jf.get(f"/Users/{jf.user_id}/Items/{ph_item['Id']}")
    steps["placeholder_item"] = {
        "name": full.get("Name"), "year": full.get("ProductionYear"),
        "provider_ids": full.get("ProviderIds"), "has_primary_image": "Primary" in (full.get("ImageTags") or {}),
        "locked": full.get("LockData"), "overview_set": bool(full.get("Overview")),
        "media_sources": len(full.get("MediaSources") or []),
    }
    log(f"placeholder visible after {steps['placeholder_visible_after_s']} s: {steps['placeholder_item']}")

    # Playback check: the stream endpoint serves the clip.
    head = jf.call("GET", f"/Videos/{ph_item['Id']}/stream", params={"static": "true"}, raw=True)
    steps["placeholder_stream_bytes"] = len(head)

    # V2: a normal metadata refresh must not add provider IDs.
    jf.post(f"/Items/{ph_item['Id']}/Refresh", params={
        "metadataRefreshMode": "FullRefresh", "imageRefreshMode": "Default", "replaceAllMetadata": "false"})
    time.sleep(8)
    after = jf.get(f"/Users/{jf.user_id}/Items/{ph_item['Id']}")
    steps["provider_ids_after_metadata_refresh"] = after.get("ProviderIds")
    steps["log_scan_lines_after_placeholder"] = [l for l in jf_log_since(marker).splitlines()
                                                 if SCAN_PATTERNS.search(l)][:20]

    # 4. Seerr scans with only the placeholder present (the OQ1 question).
    seerr_scans(admin)
    steps["seerr_status_with_placeholder"] = seerr_status(admin, "movie", tmdb)
    steps["available_events_with_placeholder"] = available_events(tmdb)
    log(f"Seerr with placeholder: {steps['seerr_status_with_placeholder']}, "
        f"MEDIA_AVAILABLE events {steps['available_events_with_placeholder']}")

    # 5. Swap in the spec's order: Radarr imports first, the placeholder goes afterwards.
    rel = f"{title.replace(' ', '.')}.{year}.1080p.WEB-DL.x264-JDPTEST"
    dl_container = f"/data/downloads/{rel}"
    gen_film(host_path(dl_container) / f"{rel}.mkv", 90, f"{title} real file")
    radarr_manual_import(r, dl_container, movie["id"])
    movie = r.get(f"/api/v3/movie/{movie['id']}")
    steps["radarr_has_file"] = movie.get("hasFile")
    real_path = movie["path"]
    marker = jf_log_tail_marker()
    t0 = time.time()
    jf_media_updated(jf, real_path, "Created")

    def real_item():
        return next((i for i in jf_find(jf, title, movies_lib)
                     if not (i.get("Path") or "").startswith(PLACEHOLDER_ROOT)), None)

    real = wait_for(real_item, "real film in Jellyfin", timeout=180, interval=0.5)
    steps["real_visible_after_s"] = round(time.time() - t0, 1)
    time.sleep(5)
    overlap = jf_find(jf, title, movies_lib)
    steps["overlap_items"] = [{"id": i["Id"], "path": i.get("Path"), "provider_ids": i.get("ProviderIds"),
                               "media_sources": len(i.get("MediaSources") or [])} for i in overlap]
    steps["log_scan_lines_after_import"] = [l for l in jf_log_since(marker).splitlines()
                                            if SCAN_PATTERNS.search(l)][:20]
    seerr_run_job(admin, "radarr-scan")
    seerr_scans(admin)
    steps["seerr_status_during_overlap"] = seerr_status(admin, "movie", tmdb)
    log(f"overlap: {len(overlap)} items, Seerr {steps['seerr_status_during_overlap']}")

    # 6. Remove the placeholder, refresh its folder only, re-check Seerr.
    shutil.rmtree(ph_host)
    jf_media_updated(jf, ph_container, "Deleted")
    wait_for(lambda: placeholder_item() is None, "placeholder gone from Jellyfin", timeout=180, interval=0.5)
    seerr_scans(admin)
    seerr_run_job(admin, "availability-sync", timeout=600)
    steps["seerr_status_final"] = seerr_status(admin, "movie", tmdb)
    steps["available_events_total"] = available_events(tmdb)
    steps["items_after_cleanup"] = len(jf_find(jf, title, movies_lib))
    log(f"final: Seerr {steps['seerr_status_final']}, MEDIA_AVAILABLE events {steps['available_events_total']}")

    out = Path(__file__).resolve().parent / "out"
    out.mkdir(exist_ok=True)
    (out / f"movie-{variant}-{tmdb}.json").write_text(json.dumps(result, indent=2))
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    main()
