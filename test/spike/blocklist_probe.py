"""OQ7 (part 2): the exact Radarr call for "remove + blocklist + search again".

Needs two visible releases for the film (made with jdpfakes.release): the first one grabbed is
blocklisted while it downloads; Radarr must then grab the other one by itself.

Usage: python3 -I test/spike/blocklist_probe.py <tmdb>
"""
from __future__ import annotations

import json
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from spike_lib import load_env, log, radarr, seerr_admin, seerr_login, wait_for  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import sab  # noqa: E402


def main() -> None:
    tmdb = int(sys.argv[1])
    env = load_env()
    admin, alice, r = seerr_admin(), seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]), radarr()
    sab("config", name="speedlimit", value="100K")
    req = alice.post("/api/v1/request", {"mediaType": "movie", "mediaId": tmdb})
    admin.post(f"/api/v1/request/{req['id']}/approve")
    first = wait_for(lambda: next(iter(r.get("/api/v3/queue", params={"pageSize": 50})["records"]), None),
                     "first grab", timeout=120)
    log(f"first grab: {first['title']} via {first['protocol']} ({first['downloadId']})")
    time.sleep(3)
    t0 = time.time()
    r.delete(f"/api/v3/queue/{first['id']}", params={"removeFromClient": "true", "blocklist": "true",
                                                     "skipRedownload": "false"})
    second = wait_for(lambda: next((q for q in r.get("/api/v3/queue", params={"pageSize": 50})["records"]
                                    if q["downloadId"] != first["downloadId"]), None),
                      "second grab", timeout=180)
    blocklist = r.get("/api/v3/blocklist", params={"pageSize": 20})["records"]
    sab_ids = {s["nzo_id"] for s in sab("queue")["queue"]["slots"]}
    result = {
        "call": "DELETE /api/v3/queue/{id}?removeFromClient=true&blocklist=true&skipRedownload=false",
        "first": first["title"], "first_protocol": first["protocol"],
        "first_removed_from_sab": first["downloadId"] not in sab_ids,
        "blocklisted": [b["sourceTitle"] for b in blocklist],
        "second": second["title"], "second_protocol": second["protocol"],
        "second_grab_after_s": round(time.time() - t0, 1),
    }
    sab("config", name="speedlimit", value="0")
    log(json.dumps(result, indent=1))
    out = Path(__file__).resolve().parent / "out"
    out.mkdir(exist_ok=True)
    (out / f"blocklist-{tmdb}.json").write_text(json.dumps(result, indent=1))


if __name__ == "__main__":
    main()
