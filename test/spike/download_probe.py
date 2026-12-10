"""OQ7 / OQ11: follow one real download through Seerr -> Radarr/Sonarr -> SABnzbd/qBittorrent -> import.

Samples every second: the arr queue, the SABnzbd queue + history and the qBittorrent torrent list.
Records the timeline, checks that the arr queue's downloadId equals SABnzbd's nzo_id (or the
qBittorrent info hash) and saves raw API responses and webhook bodies as fixtures for unit tests.

Usage:
  python3 -I test/spike/download_probe.py movie <tmdb> [--speed 1M]
  python3 -I test/spike/download_probe.py tv <tmdb> --season 1 [--speed 1M]
Writes test/spike/out/probe-<media>-<tmdb>.json and test/spike/out/fixtures/*.json
"""
from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from spike_lib import catcher, load_env, log, radarr, seerr_admin, seerr_login, sonarr, wait_for  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import qbit, sab  # noqa: E402

OUT = Path(__file__).resolve().parent / "out"


def qbit_torrents() -> list[dict]:
    try:
        return qbit().get("/api/v2/torrents/info")
    except Exception:  # noqa: BLE001
        return []


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("media", choices=("movie", "tv"))
    p.add_argument("tmdb", type=int)
    p.add_argument("--season", type=int, default=1)
    p.add_argument("--speed", default="1M", help="SABnzbd speed limit, e.g. 1M")
    p.add_argument("--timeout", type=int, default=900)
    p.add_argument("--interval", type=float, default=1.0)
    a = p.parse_args()

    env = load_env()
    admin = seerr_admin()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    arr = radarr() if a.media == "movie" else sonarr()
    sab("config", name="speedlimit", value=a.speed)
    qb = qbit()
    qb.post_form("/api/v2/transfer/setDownloadLimit", {"limit": 1024 * 1024})
    catcher().delete("/_requests")

    body = {"mediaType": a.media, "mediaId": a.tmdb}
    if a.media == "tv":
        body["seasons"] = [a.season]
    details = admin.get(f"/api/v1/{a.media}/{a.tmdb}")
    existing = (details.get("mediaInfo") or {}).get("requests") or []
    req = existing[0] if existing else alice.post("/api/v1/request", body)
    t0 = time.time()
    if req.get("status") != 2:
        admin.post(f"/api/v1/request/{req['id']}/approve")
    log(f"approved request {req['id']}")
    if existing:  # a reused request was approved before: ask the arr app to search again
        if a.media == "movie":
            mid = wait_for(lambda: next(iter(arr.get("/api/v3/movie", params={"tmdbId": a.tmdb})), None), "movie")["id"]
            arr.post("/api/v3/command", {"name": "MoviesSearch", "movieIds": [mid]})
        else:
            sid = wait_for(lambda: next(iter(arr.get("/api/v3/series", params={"tmdbId": a.tmdb})), None), "series")["id"]
            arr.post("/api/v3/command", {"name": "SeasonSearch", "seriesId": sid, "seasonNumber": a.season})

    timeline: list[dict] = []
    fixtures: dict[str, object] = {}
    seen_states: set[str] = set()
    done_at = None
    while time.time() - t0 < a.timeout:
        now = round(time.time() - t0, 1)
        queue = arr.get("/api/v3/queue", params={"includeUnknownMovieItems" if a.media == "movie"
                                                  else "includeUnknownSeriesItems": "true",
                                                  "pageSize": 50})
        sq = sab("queue")
        sh = sab("history", limit=5)
        qt = qbit_torrents()
        sample = {"t": now,
                  "arr": [{k: r.get(k) for k in ("id", "downloadId", "protocol", "downloadClient", "status",
                                                  "trackedDownloadStatus", "trackedDownloadState", "size",
                                                  "sizeleft", "timeleft", "statusMessages", "errorMessage",
                                                  "title", "movieId", "seriesId", "episodeId")}
                          for r in queue.get("records", [])],
                  "sab_queue": [{k: s.get(k) for k in ("nzo_id", "status", "percentage", "mb", "mbleft",
                                                        "timeleft", "cat", "direct_unpack", "filename")}
                                for s in sq["queue"]["slots"]],
                  "sab_history": [{k: s.get(k) for k in ("nzo_id", "status", "action_line", "fail_message",
                                                          "stage_log", "download_time", "postproc_time",
                                                          "completed", "name", "storage")}
                                  for s in sh["history"]["slots"]],
                  "qbit": [{k: t.get(k) for k in ("hash", "name", "state", "progress", "eta", "dlspeed",
                                                   "size", "amount_left", "category")} for t in qt]}
        timeline.append(sample)
        for r in sample["arr"]:
            key = f"arr:{r['status']}/{r['trackedDownloadState']}"
            if key not in seen_states:
                seen_states.add(key)
                fixtures[f"{a.media}-queue-{r['status']}-{r['trackedDownloadState']}"] = queue
                log(f"{now:>6}s {key} downloadId={r['downloadId']}")
        for s in sample["sab_queue"]:
            key = f"sabq:{s['status']}"
            if key not in seen_states:
                seen_states.add(key)
                fixtures[f"sab-queue-{s['status']}"] = sq
                log(f"{now:>6}s {key} {s['nzo_id']} {s['percentage']}%")
        for s in sample["sab_history"]:
            key = f"sabh:{s['status']}"
            if key not in seen_states:
                seen_states.add(key)
                fixtures[f"sab-history-{s['status']}"] = sh
                log(f"{now:>6}s {key} {s['nzo_id']} action={s['action_line']!r}")
        for t in sample["qbit"]:
            key = f"qbit:{t['state']}"
            if key not in seen_states:
                seen_states.add(key)
                fixtures[f"qbit-torrents-{t['state']}"] = qt
                log(f"{now:>6}s {key} {t['hash']} {round(t['progress'] * 100)}%")
        if a.media == "movie":
            movie = next(iter(arr.get("/api/v3/movie", params={"tmdbId": a.tmdb})), None)
            if movie and movie.get("hasFile") and not sample["arr"]:
                done_at = now
                break
        else:
            series = next(iter(arr.get("/api/v3/series", params={"tmdbId": a.tmdb})), None)
            stats = (series or {}).get("statistics") or {}
            if series and stats.get("episodeFileCount") and not sample["arr"] and now > 20:
                done_at = now
                break
        time.sleep(a.interval)

    log(f"imported after {done_at} s" if done_at else "timed out")
    hooks = catcher().get("/_requests")
    for h in hooks:
        try:
            body = json.loads(h["body"])
        except ValueError:
            continue
        name = h["path"].strip("/") + "-" + str(body.get("eventType") or body.get("notification_type") or "x")
        fixtures[f"webhook-{name}"] = body

    # downloadId check
    ids = {r["downloadId"] for s in timeline for r in s["arr"] if r.get("downloadId")}
    nzo = {s["nzo_id"] for smp in timeline for s in smp["sab_queue"] + smp["sab_history"]}
    hashes = {t["hash"].upper() for smp in timeline for t in smp["qbit"]}
    result = {"media": a.media, "tmdb": a.tmdb, "imported_after_s": done_at, "states_seen": sorted(seen_states),
              "arr_download_ids": sorted(ids), "download_id_matches_sab_nzo_id": bool(ids & nzo),
              "download_id_matches_qbit_hash": bool({i.upper() for i in ids} & hashes),
              "timeline": timeline}
    OUT.mkdir(exist_ok=True)
    (OUT / f"probe-{a.media}-{a.tmdb}.json").write_text(json.dumps(result, indent=1))
    fdir = OUT / "fixtures"
    fdir.mkdir(exist_ok=True)
    for name, data in fixtures.items():
        (fdir / f"{name}.json").write_text(json.dumps(data, indent=1))
    log(f"downloadId==nzo_id: {result['download_id_matches_sab_nzo_id']}, "
        f"downloadId==qbit hash: {result['download_id_matches_qbit_hash']}, fixtures: {len(fixtures)}")


if __name__ == "__main__":
    main()
