"""Capture the download states the tracking core has to map, as fixtures (needs seed_releases.sh).

A background sampler saves one fixture per *new* state it sees in the SABnzbd queue and history,
qBittorrent, and the Radarr/Sonarr queue (file name = state key). Scenarios, one after another:

  unpack   Sprite Fright, PPMd archive: Downloading -> Verifying -> Extracting (timed) -> import
  pause    pause and resume in SABnzbd (Sprite Fright) and qBittorrent 5 (Elephants Dream)
  fail     Glass Half, broken NZB: SABnzbd Failed, then Radarr drops it (history only)
  blocked  Big Buck Bunny, 1-minute file: Radarr refuses the import as a sample
  pack     Pioneer One season 1 as a pack: several Sonarr queue records with one downloadId
  seerr    bob's request declined; Sprite Fright's request after it became available
  delete   Sprite Fright deleted in Radarr (MovieDelete / MovieFileDelete webhooks)

Usage: python3 -I test/spike/states_probe.py [scenario ...]
Writes test/spike/out/states/
"""
from __future__ import annotations

import json
import sys
import threading
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from spike_lib import log, seerr_run_job  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import (  # noqa: E402
    HttpError, catcher, fakes, load_env, qbit, radarr, sab, seerr_admin, seerr_login, sonarr, wait_for,
)

OUT = Path(__file__).resolve().parent / "out" / "states"
SEEN: set[str] = set()
TIMELINE: list[dict] = []
STOP = threading.Event()
LOCK = threading.Lock()


def save(name: str, data) -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    (OUT / f"{name}.json").write_text(json.dumps(data, indent=1))


def first_seen(key: str, data) -> None:
    with LOCK:
        if key in SEEN:
            return
        SEEN.add(key)
    save(key.replace(" ", "_").replace("/", "-"), data)
    log(f"new state: {key}")


def sample_once() -> None:
    q = sab("queue")
    for slot in q["queue"]["slots"]:
        first_seen(f"sab-queue-{slot['status'].lower()}", q)
        TIMELINE.append({"t": time.time(), "src": "sab-queue", "id": slot["nzo_id"], "name": slot["filename"],
                         "status": slot["status"], "pct": slot.get("percentage")})
    h = sab("history", limit=10)
    for slot in h["history"]["slots"]:
        first_seen(f"sab-history-{slot['status'].lower()}", h)
        if slot["status"] not in ("Completed", "Failed"):
            TIMELINE.append({"t": time.time(), "src": "sab-history", "id": slot["nzo_id"], "name": slot["name"],
                             "status": slot["status"], "action": slot.get("action_line")})
    try:
        tor = qbit().get("/api/v2/torrents/info")
    except Exception:  # noqa: BLE001
        tor = []
    for t in tor:
        if t.get("category") in ("radarr", "sonarr"):
            first_seen(f"qbit-{t['state']}", tor)
    for app, client in (("radarr", radarr()), ("sonarr", sonarr())):
        page = client.get("/api/v3/queue", params={"pageSize": 50, "includeUnknownMovieItems": "true",
                                                    "includeUnknownSeriesItems": "true"})
        ids: dict[str, int] = {}
        for rec in page["records"]:
            key = f"{app}-queue-{rec.get('status')}-{rec.get('trackedDownloadState')}-{rec.get('trackedDownloadStatus')}"
            first_seen(key.lower(), page)
            ids[rec.get("downloadId", "")] = ids.get(rec.get("downloadId", ""), 0) + 1
        if any(n > 1 for n in ids.values()):
            first_seen(f"{app}-queue-pack", page)


def sampler() -> None:
    while not STOP.is_set():
        try:
            sample_once()
        except Exception as e:  # noqa: BLE001
            log(f"sampler error: {str(e)[:120]}")
        time.sleep(0.5)


def request_movie(tmdb: int, user) -> dict:
    admin = seerr_admin()
    details = admin.get(f"/api/v1/movie/{tmdb}")
    existing = (details.get("mediaInfo") or {}).get("requests") or []
    req = existing[0] if existing else user.post("/api/v1/request", {"mediaType": "movie", "mediaId": tmdb})
    if req.get("status") != 2:
        admin.post(f"/api/v1/request/{req['id']}/approve")
    return req


def radarr_movie(tmdb: int) -> dict:
    return wait_for(lambda: next(iter(radarr().get("/api/v3/movie", params={"tmdbId": tmdb})), None),
                    f"radarr movie {tmdb}", timeout=120)


def in_radarr_queue(movie_id: int) -> list[dict]:
    return [r for r in radarr().get("/api/v3/queue", params={"pageSize": 50})["records"] if r.get("movieId") == movie_id]


def sab_slot(name_part: str) -> dict | None:
    return next((s for s in sab("queue")["queue"]["slots"] if name_part in s["filename"]), None)


def scen_unpack(alice) -> None:
    sab("config", name="speedlimit", value="2M")
    request_movie(891761, alice)
    m = radarr_movie(891761)
    wait_for(lambda: radarr().get(f"/api/v3/movie/{m['id']}").get("hasFile"), "Sprite Fright imported", timeout=900)
    spans = [e for e in TIMELINE if "Sprite" in e.get("name", "") and e["src"] == "sab-history"]
    by = {}
    for e in spans:
        by.setdefault(e["status"], [e["t"], e["t"]])[1] = e["t"]
    save("timing-sprite-unpack", {k: round(v[1] - v[0], 1) for k, v in by.items()})
    save("sab-history-sprite-completed", sab("history", limit=5))
    log(f"unpack timing: { {k: round(v[1] - v[0], 1) for k, v in by.items()} }")


def scen_pause(alice) -> None:
    # SABnzbd: pause a job while it downloads (Cosmos, repair release), then resume.
    sab("config", name="speedlimit", value="500K")
    request_movie(358332, alice)
    slot = wait_for(lambda: sab_slot("Cosmos"), "Cosmos in SABnzbd", timeout=300)
    sab("queue", name="pause", value=slot["nzo_id"])
    time.sleep(3)
    save("sab-queue-job-paused", sab("queue"))
    m = radarr_movie(358332)
    wait_for(lambda: any(r.get("status") == "paused" for r in in_radarr_queue(m["id"])), "radarr sees pause", timeout=120)
    save("radarr-queue-job-paused", radarr().get("/api/v3/queue", params={"pageSize": 50}))
    sab("queue", name="resume", value=slot["nzo_id"])
    sab("config", name="speedlimit", value="2M")

    # qBittorrent 5: which pause endpoint exists, and what state names appear.
    qb = qbit()
    qb.post_form("/api/v2/transfer/setDownloadLimit", {"limit": 256 * 1024})
    request_movie(9761, alice)
    t = wait_for(lambda: next((x for x in qb.get("/api/v2/torrents/info") if "Elephants" in x["name"]), None),
                 "Elephants Dream in qBittorrent", timeout=300)
    api = {}
    for ep in ("pause", "stop"):
        try:
            qb.post_form(f"/api/v2/torrents/{ep}", {"hashes": t["hash"]})
            api[ep] = "ok"
        except HttpError as e:
            api[ep] = e.status
    time.sleep(3)
    save("qbit-torrent-stopped", qb.get("/api/v2/torrents/info", params={"hashes": t["hash"]}))
    m = radarr_movie(9761)
    wait_for(lambda: any(r.get("status") == "paused" for r in in_radarr_queue(m["id"])), "radarr sees stop", timeout=120)
    save("radarr-queue-torrent-stopped", radarr().get("/api/v3/queue", params={"pageSize": 50}))
    for ep in ("resume", "start"):
        try:
            qb.post_form(f"/api/v2/torrents/{ep}", {"hashes": t["hash"]})
            api[ep] = "ok"
        except HttpError as e:
            api[ep] = e.status
    qb.post_form("/api/v2/transfer/setDownloadLimit", {"limit": 0})
    save("qbit-pause-api", {"version": qb.call("GET", "/api/v2/app/version", raw=True).decode(), "endpoints": api})
    log(f"qbit pause api: {api}")


def scen_fail(alice) -> None:
    request_movie(420577, alice)
    m = radarr_movie(420577)
    wait_for(lambda: any(s["status"] == "Failed" and "Glass" in s["name"] for s in sab("history", limit=10)["history"]["slots"]),
             "Glass Half failed in SABnzbd", timeout=600)
    wait_for(lambda: not in_radarr_queue(m["id"]), "Radarr dropped it from the queue", timeout=300)
    save("radarr-queue-after-failure", radarr().get("/api/v3/queue", params={"pageSize": 50}))
    save("radarr-history-movie-failed", radarr().get("/api/v3/history/movie", params={"movieId": m["id"]}))
    save("radarr-history-downloadfailed", radarr().get("/api/v3/history", params={"eventType": 4, "pageSize": 10}))
    save("radarr-blocklist-after-failure", radarr().get("/api/v3/blocklist", params={"pageSize": 10}))


def scen_blocked(alice) -> None:
    request_movie(10378, alice)
    m = radarr_movie(10378)
    rec = wait_for(lambda: next((r for r in in_radarr_queue(m["id"])
                                 if r.get("trackedDownloadState") in ("importBlocked", "importPending", "failedPending")
                                 and r.get("statusMessages")), None),
                   "Big Buck Bunny import blocked", timeout=900)
    save("radarr-queue-import-blocked", radarr().get("/api/v3/queue", params={"pageSize": 50}))
    log(f"blocked: {rec.get('trackedDownloadState')} {rec.get('statusMessages')}")


def scen_pack(alice) -> None:
    f = fakes()
    for rid in ("po-e03", "po-e04", "po-e05"):
        f.post(f"/_catalog/{rid}/visible", {"visible": False})
    f.post("/_catalog/po-s01-pack/visible", {"visible": True})
    admin = seerr_admin()
    details = admin.get("/api/v1/tv/33050")
    existing = (details.get("mediaInfo") or {}).get("requests") or []
    req = existing[0] if existing else alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": 33050, "seasons": [1]})
    if req.get("status") != 2:
        admin.post(f"/api/v1/request/{req['id']}/approve")
    sid = wait_for(lambda: next(iter(sonarr().get("/api/v3/series", params={"tvdbId": 170551})), None), "series")["id"]
    if existing:
        sonarr().post("/api/v3/command", {"name": "SeasonSearch", "seriesId": sid, "seasonNumber": 1})
    wait_for(lambda: "sonarr-queue-pack" in SEEN, "pack in the Sonarr queue", timeout=600)
    save("sonarr-episodes-during-pack", sonarr().get("/api/v3/episode", params={"seriesId": sid}))
    wait_for(lambda: all(e.get("hasFile") for e in sonarr().get("/api/v3/episode", params={"seriesId": sid})
                         if e["seasonNumber"] == 1), "pack imported", timeout=900)
    save("sonarr-episodes-after-pack", sonarr().get("/api/v3/episode", params={"seriesId": sid}))
    for rid in ("po-e03", "po-e04", "po-e05"):
        f.post(f"/_catalog/{rid}/visible", {"visible": True})
    f.post("/_catalog/po-s01-pack/visible", {"visible": False})


def scen_seerr(bob) -> None:
    admin = seerr_admin()
    details = admin.get("/api/v1/movie/45745")
    existing = (details.get("mediaInfo") or {}).get("requests") or []
    req = existing[0] if existing else bob.post("/api/v1/request", {"mediaType": "movie", "mediaId": 45745})
    if req.get("status") == 1:
        admin.post(f"/api/v1/request/{req['id']}/decline")
    save("seerr-request-declined", admin.get(f"/api/v1/request/{req['id']}"))
    save("seerr-requests-all", admin.get("/api/v1/request", params={"take": 50, "filter": "all"}))
    seerr_run_job(admin, "jellyfin-recently-added-scan")
    seerr_run_job(admin, "radarr-scan")
    save("seerr-movie-available", admin.get("/api/v1/movie/891761"))
    save("seerr-requests-after-available", admin.get("/api/v1/request", params={"take": 50, "filter": "all"}))


def scen_delete(_alice) -> None:
    m = radarr_movie(891761)
    radarr().delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
    time.sleep(3)


def dump_webhooks() -> None:
    by: dict[str, dict] = {}
    for r in catcher().get("/_requests"):
        try:
            body = json.loads(r["body"] or "null")
        except ValueError:
            continue
        if not isinstance(body, dict):
            continue
        event = body.get("eventType") or body.get("notification_type") or "unknown"
        by.setdefault(f"webhook-{r['path'].strip('/')}-{event}", body)
    for name, body in by.items():
        save(name.lower(), body)
    log(f"webhook kinds: {sorted(by)}")


SCENARIOS = {"unpack": scen_unpack, "pause": scen_pause, "fail": scen_fail, "blocked": scen_blocked,
             "pack": scen_pack, "seerr": scen_seerr, "delete": scen_delete}


def main() -> None:
    env = load_env()
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    bob = seerr_login(env["JF_USER2"], env["JF_USER2_PASS"])
    wanted = sys.argv[1:] or list(SCENARIOS)
    th = threading.Thread(target=sampler, daemon=True)
    th.start()
    try:
        for name in wanted:
            log(f"=== {name}")
            try:
                SCENARIOS[name](bob if name == "seerr" else alice)
            except Exception as e:  # noqa: BLE001
                log(f"scenario {name} failed: {str(e)[:300]}")
    finally:
        STOP.set()
        th.join(timeout=5)
        save("timeline", TIMELINE)
        dump_webhooks()
        log(f"states seen: {sorted(SEEN)}")


if __name__ == "__main__":
    main()
