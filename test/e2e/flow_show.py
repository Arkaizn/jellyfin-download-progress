"""End-to-end show flow on the TEST stack: a new show (season 1 of Pioneer One) with single-episode releases.

Checks: the season card and a placeholder series in the Shows library at approval; episodes arrive one by one
(a second episode into a season Jellyfin already knows); the real series carries a TVDB id so episodes count as
done; the placeholder series leaves Jellyfin once the real show is there; the card never shows "missing".

Usage: python3 -I test/e2e/flow_show.py [--speed 2M]
Writes test/e2e/out/flow-show.json
"""
from __future__ import annotations

import argparse
import json
import shutil
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "spike"))
from spike_lib import jf_log_since, jf_log_tail_marker  # noqa: E402
from stack import (  # noqa: E402
    JELLYFIN, Client, fakes, jellyfin_admin, jellyfin_login, load_env, qbit, sab, seerr_admin, seerr_login, sonarr, wait_for,
)

TMDB, TVDB, TITLE = 33050, 170551, "Pioneer One"
KEY = f"tv:{TVDB}:s1"
OUT = Path(__file__).resolve().parent / "out"


def clean_slate(jf) -> None:
    s, so = seerr_admin(), sonarr()
    for series in so.get("/api/v3/series", params={"tvdbId": TVDB}):
        so.delete(f"/api/v3/series/{series['id']}", params={"deleteFiles": "true", "addImportListExclusion": "false"})
    # Leftovers of an earlier run: running downloads and episode files Sonarr did not delete.
    sab("queue", name="delete", value="all", del_files="1")
    q = qbit()
    hashes = [t["hash"] for t in q.get("/api/v2/torrents/info") if t["name"].startswith("Pioneer.One")]
    if hashes:
        q.post_form("/api/v2/torrents/delete", {"hashes": "|".join(hashes), "deleteFiles": "true"})
    shutil.rmtree(Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "shows" / TITLE, ignore_errors=True)
    # Jellyfin must forget the old real series too, or the new request counts as "already in the library".
    jf.post("/Library/Media/Updated", {"Updates": [{"Path": f"/data/shows/{TITLE}", "UpdateType": "Deleted"}]})
    wait_for(lambda: not [x for x in series_items(jf) if "/placeholders/" not in (x.get("Path") or "")] or None,
             "old real series gone from Jellyfin", timeout=180, interval=1)
    media = (s.get(f"/api/v1/tv/{TMDB}").get("mediaInfo") or {}).get("id")
    if media:
        s.delete(f"/api/v1/media/{media}")
    f = fakes()
    for rid in ("po-e03", "po-e04", "po-e05"):
        f.post(f"/_catalog/{rid}/visible", {"visible": True})
    f.post("/_catalog/po-s01-pack/visible", {"visible": False})


def knock(jf) -> bool:
    """Seerr sends no webhook for a deleted request: knock so the plugin reads again now."""
    secret = jf.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    Client(JELLYFIN, headers={"Authorization": f"Bearer {secret}"}).post(
        "/DownloadProgress/Webhook/seerr", {"notification_type": "TEST_NOTIFICATION"})
    return True


def card(client) -> dict | None:
    return next((c for c in client.get("/DownloadProgress/Items")["Items"] if c["Key"] == KEY), None)


def series_items(jf) -> list[dict]:
    items = jf.get("/Items", params={"Recursive": "true", "IncludeItemTypes": "Series", "Fields": "Path,ProviderIds",
                                     "userId": jf.user_id})["Items"]
    return [i for i in items if i["Name"].startswith(TITLE)]


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--speed", default="2M")
    a = p.parse_args()
    env = load_env()
    jf = jellyfin_admin()
    alice_jf = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    alice = seerr_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []
    result: dict = {}

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    clean_slate(jf)
    sab("config", name="speedlimit", value=a.speed)
    wait_for(lambda: knock(jf) and card(jf) is None and all("/placeholders/" not in (s.get("Path") or "") for s in series_items(jf)),
             "old card and placeholder gone", timeout=180, interval=5)
    marker = jf_log_tail_marker()

    alice.post("/api/v1/request", {"mediaType": "tv", "mediaId": TMDB, "seasons": [1]})
    c = wait_for(lambda: card(alice_jf), "season card", timeout=30, interval=0.2)
    check(c["Step"] == "PendingApproval" and c["Mine"] and c["Kind"] == "season", "pending season card, mine")

    t1 = time.time()
    r = jf.post("/DownloadProgress/Admin/Items/Action", {"Key": KEY, "Action": "Approve"})
    check(r["Ok"], f"approve: {r['Message']}")
    try:
        ph = wait_for(lambda: next((s for s in series_items(jf) if "/placeholders/" in (s.get("Path") or "")), None),
                      "placeholder series in Jellyfin", timeout=60, interval=0.3)
    except TimeoutError:
        for label, params in (
            ("admin no user", {"Recursive": "true", "Fields": "Path"}),
            ("alice user", {"Recursive": "true", "Fields": "Path", "userId": alice_jf.user_id}),
            ("admin user", {"Recursive": "true", "Fields": "Path", "userId": jf.user_id}),
        ):
            items = (alice_jf if label.startswith("alice") else jf).get("/Items", params=params)["Items"]
            print("DIAG", label, [(i["Type"], i["Name"], i.get("Path")) for i in items if "placeholders/shows" in (i.get("Path") or "")])
        raise
    result["approve_to_placeholder_s"] = round(time.time() - t1, 2)
    check(True, f"placeholder series after {result['approve_to_placeholder_s']} s: {ph['Path']}")
    check(result["approve_to_placeholder_s"] <= 15, "placeholder within seconds of approval")
    eps = wait_for(lambda: jf.get("/Items", params={"ParentId": ph["Id"], "Recursive": "true", "IncludeItemTypes": "Episode",
                                                     "userId": jf.user_id})["Items"] or None,
                   "placeholder episode", timeout=20, interval=0.3)
    check(len(eps) == 1, f"placeholder series has its one 'not ready' episode ({len(eps)})")

    summaries, done_seen = [], set()
    deadline = time.time() + 1500
    final = None
    while time.time() < deadline:
        c = card(alice_jf)
        if c:
            s = c.get("Summary") or {}
            line = (c["Step"], s.get("Done"), s.get("Total"), tuple((x["State"], x["Count"]) for x in s.get("States", [])))
            if not summaries or summaries[-1] != line:
                print(f"     {time.time() - t1:7.1f}s  {line}", flush=True)
                summaries.append(line)
            done_seen.add(s.get("Done") or 0)
            if (s.get("Done") or 0) >= 2:
                final = c
                break
        time.sleep(0.5)

    # E05 comes by torrent; the fake torrent keeps its hash between runs, so Sonarr may count it as imported
    # already and skip it. The two Usenet episodes are the reliable ones.
    check(final is not None, "the aired episodes with Usenet releases became done")
    check(all(len(x[3]) <= 2 for x in summaries), "never more than two states on the card")
    check(all("missing" not in [y[0] for y in x[3]] for x in summaries), "never 'missing'")
    dones = [x[1] or 0 for x in summaries]
    check(all(a <= b for a, b in zip(dones, dones[1:])), f"done count never went back ({dones})")
    real = [s for s in series_items(jf) if "/placeholders/" not in (s.get("Path") or "")]
    check(len(real) == 1, "one real series in Jellyfin")
    if real:
        check("Tvdb" in (real[0].get("ProviderIds") or {}), f"real series carries a TVDB id ({real[0].get('ProviderIds')})")
    gone = wait_for(lambda: all("/placeholders/" not in (s.get("Path") or "") for s in series_items(jf)) or None,
                    "placeholder series gone", timeout=60, interval=0.5)
    check(bool(gone), "placeholder series left Jellyfin")
    folder = Path(__file__).resolve().parents[1] / "stack" / "data" / "media" / "placeholders" / "shows"
    check(not any(folder.glob(f"{TITLE}*")), "placeholder folder deleted on disk")
    log = jf_log_since(marker)
    check("Scan Media Library" not in log, "no full library scan ran")
    result["summaries"] = summaries
    OUT.mkdir(exist_ok=True)
    (OUT / "flow-show.json").write_text(json.dumps(result, indent=1, default=list))
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
