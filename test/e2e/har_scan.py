"""Secret scan (spec: Security): no API key, password or webhook URL in any HTTP response to the browser, the
injected scripts, or the Jellyfin and plugin logs. The inbound webhook secret may appear only in the admin
settings response (admins copy it into Seerr/Radarr/Sonarr).

Records a headless session as HAR (test/e2e/browser/har_session.mjs), then searches the HARs and the Jellyfin
logs for every secret of the TEST stack.

Usage: python3 -I test/e2e/har_scan.py
"""
from __future__ import annotations

import base64
import json
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "test" / "stack" / "lib"))
from stack import load_env  # noqa: E402

DATA = ROOT / "test" / "stack" / "data"
PLUGIN_SECRETS = DATA / "jellyfin/config/plugins/configurations/DownloadProgress/secrets.json"
OUT = ROOT / "test" / "e2e" / "out"


def variants(secret: str) -> set[str]:
    """The secret as it could appear: plain, URL-encoded, base64 (for keys stored that way, the raw form too)."""
    from urllib.parse import quote
    v = {secret, quote(secret, safe=""), base64.b64encode(secret.encode()).decode()}
    return {x for x in v if len(x) >= 8}


def main() -> int:
    env = load_env()
    plugin = json.loads(PLUGIN_SECRETS.read_text())
    secrets = {f"plugin:{k}": v for k, v in plugin.items() if v}
    for k in ("SAB_API_KEY", "SAB_NZB_KEY", "QBIT_PASS", "JF_ADMIN_PASS", "JF_USER1_PASS"):
        secrets[f"env:{k}"] = env[k]
    print(f"   scanning for {len(secrets)} secrets")

    r = subprocess.run([str(ROOT / "scripts/browser.sh"), "har_session.mjs"], capture_output=True, text=True, timeout=600)
    if "HAR written" not in r.stdout:
        print(r.stdout[-2000:], r.stderr[-2000:])
        return 1

    failures: list[str] = []
    allowed_inbound = 0
    for har_name in ("har-admin.har", "har-user.har"):
        har = json.loads((OUT / har_name).read_text())
        entries = har["log"]["entries"]
        print(f"   {har_name}: {len(entries)} requests")
        for e in entries:
            url = e["request"]["url"]
            resp = e["response"]
            text = resp.get("content", {}).get("text") or ""
            if resp.get("content", {}).get("encoding") == "base64":
                try:
                    text = base64.b64decode(text).decode("utf-8", "replace")
                except ValueError:
                    pass
            body = "\n".join([text, json.dumps(resp.get("headers", []))])
            for name, value in secrets.items():
                if name.startswith("env:JF_") or name.startswith("env:QBIT"):
                    hit = any(v in body for v in variants(value))  # passwords: only responses (the login form posts them)
                else:
                    hit = any(v in body or v in url for v in variants(value)) or any(v in json.dumps(e["request"]) for v in variants(value))
                if not hit:
                    continue
                if name == "plugin:InboundWebhookSecret" and har_name == "har-admin.har" and "/DownloadProgress/Admin/Settings" in url:
                    allowed_inbound += 1
                    continue
                failures.append(f"{name} in {har_name}: {url.split('?')[0]}")

    logs = sorted((DATA / "jellyfin/config/log").glob("*.log"))
    for log in logs:
        text = log.read_text(errors="replace")
        for name, value in secrets.items():
            if any(v in text for v in variants(value)):
                failures.append(f"{name} in log {log.name}")
    print(f"   {len(logs)} Jellyfin log files searched")

    for f in failures:
        print("FAIL " + f)
    print(f"ok   inbound secret only in the admin settings response ({allowed_inbound} time(s))" if allowed_inbound else "   (inbound secret not loaded in this session)")
    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
