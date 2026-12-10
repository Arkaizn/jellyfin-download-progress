"""Capture read-only API responses from the test stack as fixtures for the plugin's unit tests.

Usage: python3 -I test/spike/capture_api.py
Writes test/spike/out/fixtures/api-*.json (copy the ones the tests need into tests/.../Fixtures).
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from spike_lib import radarr, seerr_admin, sonarr  # noqa: E402

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import qbit, sab  # noqa: E402

OUT = Path(__file__).resolve().parent / "out" / "fixtures"


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    s, r, so = seerr_admin(), radarr(), sonarr()
    caps = {
        "api-seerr-requests": s.get("/api/v1/request", params={"take": 50, "filter": "all", "sort": "added"}),
        "api-seerr-request-count": s.get("/api/v1/request/count"),
        "api-seerr-movie-133701": s.get("/api/v1/movie/133701"),
        "api-seerr-tv-33050": s.get("/api/v1/tv/33050"),
        "api-radarr-movies": r.get("/api/v3/movie"),
        "api-radarr-rootfolders": r.get("/api/v3/rootfolder"),
        "api-radarr-history": r.get("/api/v3/history", params={"pageSize": 30, "sortKey": "date",
                                                                "sortDirection": "descending"}),
        "api-radarr-blocklist": r.get("/api/v3/blocklist", params={"pageSize": 10}),
        "api-radarr-system-status": r.get("/api/v3/system/status"),
        "api-sonarr-series": so.get("/api/v3/series"),
        "api-sonarr-rootfolders": so.get("/api/v3/rootfolder"),
        "api-sonarr-system-status": so.get("/api/v3/system/status"),
        "api-sab-version": sab("version"),
        "api-sab-queue": sab("queue"),
        "api-sab-history": sab("history", limit=20),
        "api-qbit-torrents": qbit().get("/api/v2/torrents/info"),
        "api-qbit-version": qbit().get("/api/v2/app/version"),
    }
    series = caps["api-sonarr-series"]
    if series:
        sid = series[0]["id"]
        caps["api-sonarr-episodes"] = so.get("/api/v3/episode", params={"seriesId": sid})
    for name, data in caps.items():
        (OUT / f"{name}.json").write_text(json.dumps(data, indent=1))
    print(f"captured {len(caps)} responses into {OUT}")


if __name__ == "__main__":
    main()
