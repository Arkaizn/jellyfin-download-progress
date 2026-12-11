"""Web push opt-in, server side, live on the TEST stack (spec: Security, web push).

The real delivery (browser closed, iPhone Home Screen) is a maintainer checkpoint; this checks what can be checked
without a push service: public service worker without data, signed-in key, the push-host allow-list.

Usage: python3 -I test/e2e/push_api.py
"""
from __future__ import annotations

import sys
import urllib.request
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import JELLYFIN, HttpError, jellyfin_login, load_env  # noqa: E402

KEY = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"  # RFC 8291 example key
AUTH = "BTBZMqHH6r4Tts7J_aSIgg"


def main() -> int:
    env = load_env()
    alice = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what, flush=True)
        if not cond:
            failures.append(what)

    def status(fn) -> int:
        try:
            fn()
            return 200
        except HttpError as e:
            return e.status

    with urllib.request.urlopen(JELLYFIN + "/DownloadProgress/Web/sw.js") as r:
        sw = r.read().decode()
        check(r.headers.get_content_type() == "text/javascript", "service worker served as JavaScript without sign-in")
    check("showNotification" in sw and "apikey" not in sw.lower() and "http" not in sw.replace("https?", ""), "it holds no data or addresses")
    try:
        urllib.request.urlopen(JELLYFIN + "/DownloadProgress/Push/Key")
        check(False, "the push key needs a sign-in")
    except urllib.error.HTTPError as e:
        check(e.code == 401, f"the push key needs a sign-in ({e.code})")
    key = alice.get("/DownloadProgress/Push/Key")["PublicKey"]
    check(len(key) == 87, "signed-in users get the server's public key")

    for bad in ("https://169.254.169.254/latest/meta-data", "https://catcher:8443/x", "http://fcm.googleapis.com/fcm/send/x",
                "https://fcm.googleapis.com.evil.test/x"):
        code = status(lambda: alice.post("/DownloadProgress/Push/Subscribe", {"Endpoint": bad, "P256dh": KEY, "Auth": AUTH}))
        check(code == 400, f"refused: {bad.split('/')[2]} ({code})")
    code = status(lambda: alice.post("/DownloadProgress/Push/Subscribe", {"Endpoint": "https://fcm.googleapis.com/fcm/send/x", "P256dh": "bad", "Auth": AUTH}))
    check(code == 400, "refused: broken keys")

    ep = "https://fcm.googleapis.com/fcm/send/jdp-e2e-not-a-real-token"
    alice.post("/DownloadProgress/Push/Subscribe", {"Endpoint": ep, "P256dh": KEY, "Auth": AUTH})
    check(alice.post("/DownloadProgress/Push/Status", {"Endpoint": ep})["Subscribed"], "a push-service endpoint is accepted")
    alice.post("/DownloadProgress/Push/Unsubscribe", {"Endpoint": ep})
    check(not alice.post("/DownloadProgress/Push/Status", {"Endpoint": ep})["Subscribed"], "and removed again")

    print("PASS" if not failures else f"{len(failures)} FAILED")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
