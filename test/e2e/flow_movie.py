"""End-to-end film flow on the TEST stack (spec: Verification, steps 1-4 and 7).

alice requests a released film in Seerr; the admin approves it through the plugin; the placeholder must appear
in the Movies library within seconds; the card walks the chain while alice watches; the real film replaces the
placeholder without a full library scan; the placeholder folder is gone.

Usage: python3 -I test/e2e/flow_movie.py [tmdb] [--speed 2M]
Writes test/e2e/out/flow-movie-<tmdb>.json
"""
from __future__ import annotations

import argparse
import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "spike"))
from spike_lib import jf_log_since, jf_log_tail_marker  # noqa: E402
from stack import (  # noqa: E402
    jellyfin_admin, jellyfin_login, load_env, radarr, sab, seerr_admin, seerr_login, wait_for,
)

OUT = Path(__file__).resolve().parent / "out"


def clean_slate(tmdb: int) -> None:
    s, r = seerr_admin(), radarr()
    for m in r.get("/api/v3/movie", params={"tmdbId": tmdb}):
        r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
    media = (s.get(f"/api/v1/movie/{tmdb}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")


def card(client, tmdb: int) -> dict | None:
    return next((c for c in client.get("/DownloadProgress/Items")["Items"] if c["Key"] == f"movie:{tmdb}"), None)


def jf_movies(jf, title: str) -> list[dict]:
    return jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Movie", "SearchTerm": title,
                                    "Fields": "Path", "userId": jf.user_id})["Items"]


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("tmdb", type=int, nargs="?", default=133701)
    p.add_argument("--title", default="Tears of Steel")
    p.add_argument("--speed", default="2M")
    a = p.parse_args()
    env = load_env()
    jf = jellyfin_admin()
    alice_jf = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []
    result: dict = {"tmdb": a.tmdb, "steps": []}

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    clean_slate(a.tmdb)
    sab("config", name="speedlimit", value=a.speed)
    wait_for(lambda: card(jf, a.tmdb) is None, "old card gone", timeout=120)
    marker = jf_log_tail_marker()

    t0 = time.time()
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": a.tmdb})
    c = wait_for(lambda: card(alice_jf, a.tmdb), "card for the request", timeout=30, interval=0.2)
    result["request_to_card_s"] = round(time.time() - t0, 2)
    check(c["Step"] == "PendingApproval" and c["Mine"], f"pending card, mine, after {result['request_to_card_s']} s")
    check(result["request_to_card_s"] <= 5, "request reaches the screen within 5 s")
    check("Requesters" not in c, "alice's own view carries no requester names")

    t1 = time.time()
    r = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": f"movie:{a.tmdb}", "Action": "Approve"})
    check(r["Ok"], f"approve through the plugin: {r['Message']}")
    ph = wait_for(lambda: next((m for m in jf_movies(jf, a.title) if "/placeholders/" in (m.get("Path") or "")), None),
                  "placeholder in Jellyfin", timeout=120, interval=0.3)
    result["approve_to_placeholder_s"] = round(time.time() - t1, 2)
    check(True, f"placeholder in Movies after {result['approve_to_placeholder_s']} s: {ph['Path']}")
    check(result["approve_to_placeholder_s"] <= 15, "placeholder within seconds of approval")

    seen: list[tuple[float, str, float]] = []
    final = None
    deadline = time.time() + 1200
    while time.time() < deadline:
        c = card(alice_jf, a.tmdb)
        if c:
            entry = (round(time.time() - t1, 1), c["Step"], round(c.get("Progress", 0), 3))
            if not seen or seen[-1][1] != entry[1]:
                print(f"     {entry[0]:7.1f}s  {entry[1]}  {entry[2]}", flush=True)
            seen.append(entry)
            if c["Step"] == "Ready":
                final = c
                break
            if c.get("Attention") and c["Attention"] not in ("ClientUnavailable",):
                print("     attention:", c["Attention"], flush=True)
        time.sleep(0.5)
    result["steps"] = [s for i, s in enumerate(seen) if i == 0 or seen[i - 1][1] != s[1]]
    check(final is not None, "card reached Ready")
    if final:
        result["approve_to_ready_s"] = round(time.time() - t1, 1)
        check(bool(final.get("ItemId")), "Ready card links the real item")
        steps = [s[1] for s in result["steps"]]
        check("Downloading" in steps, "card showed Downloading")
        dl = [s for s in seen if s[1] == "Downloading"]
        check(len({s[2] for s in dl}) >= 3, f"progress moved ({len({s[2] for s in dl})} distinct values)")
        movies = jf_movies(jf, a.title)
        check(all("/placeholders/" not in (m.get("Path") or "") for m in wait_for(
            lambda: (lambda ms: ms if all("/placeholders/" not in (m.get("Path") or "") for m in ms) else None)(jf_movies(jf, a.title)),
            "placeholder gone from Jellyfin", timeout=60, interval=0.5)), "placeholder gone from Jellyfin")
        check(any(m["Id"].replace("-", "") == final["ItemId"].replace("-", "") for m in jf_movies(jf, a.title)), "real film in Jellyfin")
        folder = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders" / "movies"
        check(not any(folder.glob(f"{a.title}*")), "placeholder folder deleted on disk")

    log = jf_log_since(marker)
    check("Scan Media Library" not in log and "RefreshLibrary" not in log, "no full library scan ran")
    result["refresh_lines"] = [l[:200] for l in log.splitlines() if "Refreshed /" in l][:20]
    result["request_id"] = req["id"]
    OUT.mkdir(exist_ok=True)
    (OUT / f"flow-movie-{a.tmdb}.json").write_text(json.dumps(result, indent=1))
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
