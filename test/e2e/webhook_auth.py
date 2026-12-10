"""Check inbound webhook auth on the TEST Jellyfin with direct calls, then with real calls from
Radarr, Sonarr (connection "Test") and Seerr (test notification).

Usage: python3 -I test/e2e/webhook_auth.py
"""
from __future__ import annotations

import base64
import sys
import time
import urllib.error
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import JELLYFIN, jellyfin_admin, radarr, seerr_admin, sonarr  # noqa: E402

LOG_DIR = Path(__file__).resolve().parents[1] / "stack" / "data" / "jellyfin" / "config" / "log"
HOOK_IN_STACK = "http://jellyfin:8096/DownloadProgress/Webhook/"


def post(path: str, auth: str | None) -> int:
    req = urllib.request.Request(JELLYFIN + path, data=b'{"eventType":"Test"}', method="POST",
                                 headers={"Content-Type": "application/json", **({"Authorization": auth} if auth else {})})
    try:
        with urllib.request.urlopen(req, timeout=10) as r:
            return r.status
    except urllib.error.HTTPError as e:
        return e.code


def accepted_count(source: str) -> int:
    log = sorted(LOG_DIR.glob("log_*.log"))[-1].read_text(errors="replace")
    return log.count(f"Webhook from {source} accepted")


def main() -> int:
    admin = jellyfin_admin()
    secret = admin.get("/DownloadProgress/Admin/Settings")["InboundWebhookSecret"]
    basic = "Basic " + base64.b64encode(f"radarr:{secret}".encode()).decode()
    failures = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what)
        if not cond:
            failures.append(what)

    base = "/DownloadProgress/Webhook/"
    check(post(base + "radarr", None) == 401, "no header -> 401")
    check(post(base + "radarr", "Bearer wrong") == 401, "wrong bearer -> 401")
    check(post(base + "radarr", "Basic " + base64.b64encode(b"x:wrong").decode()) == 401, "wrong basic -> 401")
    check(post(base + "radarr", f'MediaBrowser Token="{secret}"') == 401, "secret as jellyfin token -> 401")
    check(post(base + "evil", f"Bearer {secret}") == 404, "unknown source -> 404")
    check(post(base + "seerr", f"Bearer {secret}") == 204, "bearer secret -> 204")
    check(post(base + "radarr", basic) == 204, "basic secret -> 204")

    for name, app in (("Radarr", radarr()), ("Sonarr", sonarr())):
        before = accepted_count(name)
        body = {
            "name": "Download Progress", "implementation": "Webhook", "configContract": "WebhookSettings",
            "onGrab": True, "onDownload": True, "onUpgrade": True, "onImportComplete": True,
            "fields": [{"name": "url", "value": HOOK_IN_STACK + name.lower()}, {"name": "method", "value": 1},
                       {"name": "username", "value": "jdp"}, {"name": "password", "value": secret}],
        }
        if name == "Radarr":
            body |= {"onMovieDelete": True, "onMovieFileDelete": True, "onManualInteractionRequired": True}
        else:
            body |= {"onSeriesDelete": True, "onEpisodeFileDelete": True, "onManualInteractionRequired": True}
        try:
            app.post("/api/v3/notification/test", body)
            sent = True
        except Exception as e:  # noqa: BLE001
            print("   ", name, "test failed:", str(e)[:200])
            sent = False
        time.sleep(1)
        check(sent and accepted_count(name) == before + 1, f"{name} test webhook with basic auth accepted")

    seerr = seerr_admin()
    before = accepted_count("Seerr")
    cfg = seerr.get("/api/v1/settings/notifications/webhook")
    test = dict(cfg)
    test["options"] = dict(cfg["options"], webhookUrl=HOOK_IN_STACK + "seerr", authHeader=f"Bearer {secret}")
    test["enabled"] = True
    try:
        seerr.post("/api/v1/settings/notifications/webhook/test", test)
    except Exception as e:  # noqa: BLE001
        print("    seerr test failed:", str(e)[:200])
    time.sleep(2)
    check(accepted_count("Seerr") == before + 1, "Seerr test webhook with bearer auth accepted")

    log = "".join(p.read_text(errors="replace") for p in LOG_DIR.glob("log_*.log"))
    check(secret not in log, "secret never in the Jellyfin log")
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
