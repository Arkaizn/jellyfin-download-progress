"""Authorization and redaction of the plugin's user and admin endpoints on the TEST Jellyfin.

Usage: python3 -I test/e2e/api_auth.py
"""
from __future__ import annotations

import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import AUTH_CLIENT, JELLYFIN, Client, HttpError, jellyfin_admin, jellyfin_login, load_env  # noqa: E402


def main() -> int:
    env = load_env()
    admin = jellyfin_admin()
    bob = jellyfin_login(env["JF_USER2"], env["JF_USER2_PASS"])
    anon = Client(JELLYFIN, {"Authorization": AUTH_CLIENT})
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what)
        if not cond:
            failures.append(what)

    def status(client, method, path, body=None) -> int:
        try:
            client.call(method, path, body=body)
            return 200
        except HttpError as e:
            return e.status

    check(status(anon, "GET", "/DownloadProgress/Items") == 401, "anonymous Items -> 401")
    check(status(anon, "GET", "/DownloadProgress/Count") == 401, "anonymous Count -> 401")
    for path in ("/DownloadProgress/Push/Key",):
        check(status(anon, "GET", path) == 401, f"anonymous {path} -> 401")
    for path in ("/DownloadProgress/Push/Subscribe", "/DownloadProgress/Push/Unsubscribe", "/DownloadProgress/Push/Status"):
        check(status(anon, "POST", path, {"Endpoint": "https://fcm.googleapis.com/fcm/send/x"}) == 401, f"anonymous {path} -> 401")
    check(status(bob, "POST", "/DownloadProgress/Admin/Notifications/Test") == 403, "user test alert -> 403")
    check(status(anon, "POST", "/DownloadProgress/Admin/Notifications/Test") == 401, "anonymous test alert -> 401")
    for method, path in (("GET", "/DownloadProgress/Admin/ArrFolders"), ("GET", "/DownloadProgress/Admin/Overlaps"),
                         ("POST", "/DownloadProgress/Admin/Placeholders/RemoveAll"), ("GET", "/DownloadProgress/Admin/Placeholders/Problems")):
        check(status(bob, method, path) == 403, f"user {path} -> 403")
        check(status(anon, method, path) == 401, f"anonymous {path} -> 401")
    action = {"Key": "movie:1", "Action": "Remove"}
    check(status(bob, "POST", "/DownloadProgress/Admin/Items/Action", action) == 403, "user action -> 403")
    check(status(anon, "POST", "/DownloadProgress/Admin/Items/Action", action) == 401, "anonymous action -> 401")
    check(status(admin, "POST", "/DownloadProgress/Admin/Items/Action", {"Key": "movie:1", "Action": "Nope"}) == 400, "unknown action -> 400")
    bulk = {"Action": "SearchAgain", "Tab": "Requested"}
    check(status(bob, "POST", "/DownloadProgress/Admin/Items/Bulk", bulk) == 403, "user bulk -> 403")
    check(status(anon, "POST", "/DownloadProgress/Admin/Items/Bulk", bulk) == 401, "anonymous bulk -> 401")
    check(status(admin, "POST", "/DownloadProgress/Admin/Items/Bulk", {"Action": "Remove", "Tab": "Active"}) == 400, "bulk remove -> 400")
    for method, path, body in (("GET", "/DownloadProgress/Admin/Items/Targets?key=movie:1", None),
                               ("GET", "/DownloadProgress/Admin/Libraries/Scans", None),
                               ("POST", "/DownloadProgress/Admin/Libraries/Scan", {"Id": "x"})):
        check(status(bob, method, path, body) == 403, f"user {path} -> 403")
        check(status(anon, method, path, body) == 401, f"anonymous {path} -> 401")
    check(status(admin, "POST", "/DownloadProgress/Admin/Items/Action", {"Key": "movie:1", "Action": "Approve", "ProfileId": -1}) == 400, "bad profile id -> 400")
    logo = anon.call("GET", "/DownloadProgress/Web/logo-radarr.svg", raw=True)
    check(logo.lstrip().startswith(b"<svg") or b"<svg" in logo[:200], "logos load without sign-in (img tags send no token)")
    check(status(anon, "GET", "/DownloadProgress/Web/logo-secret.svg") == 404, "unknown logo name -> 404")
    r = admin.post("/DownloadProgress/Admin/Items/Action", {"Key": "movie:999999", "Action": "Remove"})
    check(r["Ok"] is False, f"unknown card -> not ok ({r['Message']})")

    a = admin.call("GET", "/DownloadProgress/Items", raw=True).decode()
    u = bob.call("GET", "/DownloadProgress/Items", raw=True).decode()
    items = json.loads(a)["Items"]
    check(json.loads(u)["IsAdmin"] is False and json.loads(a)["IsAdmin"] is True, "admin flag per caller")
    names = {n for c in items for n in c.get("Requesters") or []}
    releases = {d["Release"] for c in items for d in c.get("Downloads") or [] if d.get("Release")}
    details = {c["AttentionDetail"] for c in items if c.get("AttentionDetail")}
    links = {c[k] for c in items for k in ("ArrUrl", "ArrQueueUrl") if c.get(k)}
    check(bool(links), f"admin gets Radarr/Sonarr links ({len(links)})")
    for secret in names | releases | details | links | {"/media/", "Fake Usenet", "Fake Torrents", "SABnzbd", "qBittorrent", "ArrUrl", ":7878", ":8989"}:
        check(secret not in u, f"user response hides {secret[:40]!r}")
    check(len(json.loads(u)["Items"]) == len(items), f"user sees all {len(items)} cards (others without names)")
    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
