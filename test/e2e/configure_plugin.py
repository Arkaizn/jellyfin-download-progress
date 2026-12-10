"""Configure the Download Progress plugin in the TEST Jellyfin with the test stack's services, then check
the settings API: admin only, no secret values in any response, every connection test passes.

Usage: python3 -I test/e2e/configure_plugin.py
"""
from __future__ import annotations

import json
import urllib.parse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import (  # noqa: E402
    AUTH_CLIENT, JELLYFIN, Client, HttpError, arr_api_key, jellyfin_admin, jellyfin_login, load_env, radarr,
    seerr_admin, sonarr,
)

BASE = "/DownloadProgress/Admin"


def seerr_api_key() -> str:
    settings = json.loads((Path(__file__).resolve().parents[1] / "stack" / "data" / "seerr" / "settings.json").read_text())
    return settings["main"]["apiKey"]


def main() -> int:
    env = load_env()
    admin = jellyfin_admin()
    alice = jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    anon = Client(JELLYFIN, {"Authorization": AUTH_CLIENT})
    failures: list[str] = []

    def check(cond: bool, what: str) -> None:
        print(("ok   " if cond else "FAIL ") + what)
        if not cond:
            failures.append(what)

    secrets = {
        "SeerrApiKey": seerr_api_key(),
        "RadarrApiKey": arr_api_key("radarr"),
        "SonarrApiKey": arr_api_key("sonarr"),
        "SabnzbdApiKey": env["SAB_API_KEY"],
        "QbittorrentPassword": env["QBIT_PASS"],
    }
    admin.post(BASE + "/Settings", {
        "SeerrUrl": "http://seerr:5055", "RadarrUrl": "http://radarr:7878", "SonarrUrl": "http://sonarr:8989",
        "SabnzbdUrl": "http://sabnzbd:8080", "QbittorrentUrl": "http://qbittorrent:8080",
        "QbittorrentUsername": env["QBIT_USER"], "PlaceholderRoot": "/data/placeholders",
        "LibraryMappings": [
            {"Source": "radarr", "RootFolder": "/media/movies", "JellyfinPath": "/data/movies", "LibraryName": "Movies"},
            {"Source": "radarr", "RootFolder": "/media/anime-movies", "JellyfinPath": "/data/anime-movies", "LibraryName": "Anime Movies"},
            {"Source": "sonarr", "RootFolder": "/media/shows", "JellyfinPath": "/data/shows", "LibraryName": "Shows"},
            {"Source": "sonarr", "RootFolder": "/media/anime-shows", "JellyfinPath": "/data/anime-shows", "LibraryName": "Anime Shows"},
        ],
    })
    for name, value in secrets.items():
        admin.post(f"{BASE}/Secrets/{name}", {"Value": value})

    raw = admin.call("GET", BASE + "/Settings", raw=True).decode()
    settings = json.loads(raw)
    check(all(settings["SecretsSet"][n] for n in secrets), "all secrets reported as set")
    check(not any(v in raw for v in secrets.values()), "settings response holds no secret value")
    plugin_cfg = admin.call("GET", "/Plugins/dc5f335b-3705-44fb-af5a-0537c88d8b7e/Configuration", raw=True).decode()
    check(not any(v in plugin_cfg for v in secrets.values()), "Jellyfin's plugin configuration API holds no secret value")

    for svc in ("Seerr", "Radarr", "Sonarr", "Sabnzbd", "QBittorrent"):
        r = admin.post(f"{BASE}/Test/{svc}")
        check(r["Ok"], f"test connection {svc}: {r['Message']}")

    for who, client, expected in (("normal user", alice, 403), ("anonymous", anon, 401)):
        for method, path in (("GET", "/Settings"), ("POST", "/Test/Radarr"), ("POST", "/Secrets/RadarrApiKey")):
            try:
                client.call(method, BASE + path, body={"Value": "x"} if "Secrets" in path else None)
                check(False, f"{who} {method} {path} rejected")
            except HttpError as e:
                check(e.status == expected, f"{who} {method} {path} -> {e.status}")

    bad = [("Secrets/MarkerKey", {"Value": "x"}), ("Secrets/InboundWebhookSecret", {"Value": "x"}),
           ("Settings", {"RadarrUrl": "http://user:pw@radarr:7878"}), ("Test/http:%2F%2Fevil.test", None)]
    for path, body in bad:
        try:
            admin.post(f"{BASE}/{path}", body)
            check(False, f"admin {path} refused")
        except HttpError as e:
            check(e.status in (400, 404), f"admin {path} refused -> {e.status}")

    # Placeholder folder in every library (the one-click step of the settings page).
    for lib in admin.get(BASE + "/Libraries")["Libraries"]:
        r = admin.post(f"{BASE}/Libraries/{urllib.parse.quote(lib['Name'])}/AddPlaceholderFolder")
        check(r["Ok"], f"placeholder folder in {lib['Name']}: {r['Path']}")
    check(all(l["HasPlaceholderFolder"] for l in admin.get(BASE + "/Libraries")["Libraries"]), "every library has its placeholder folder")

    # Webhooks from Radarr, Sonarr (basic auth) and Seerr (bearer) to the plugin.
    secret = admin.get(BASE + "/Settings")["InboundWebhookSecret"]
    hook = "http://jellyfin:8096/DownloadProgress/Webhook/"
    for name, app in (("radarr", radarr()), ("sonarr", sonarr())):
        for old in [n for n in app.get("/api/v3/notification") if n["name"] == "Download Progress"]:
            app.delete(f"/api/v3/notification/{old['id']}")
        schema = next(x for x in app.get("/api/v3/notification/schema") if x["implementation"] == "Webhook")
        values = {"url": hook + name, "method": 1, "username": "jdp", "password": secret}
        for f in schema["fields"]:
            if f["name"] in values:
                f["value"] = values[f["name"]]
        for k in list(schema):
            if k.startswith("on") and isinstance(schema[k], bool) and schema.get("supports" + k[0].upper() + k[1:], True):
                schema[k] = True
        schema["name"] = "Download Progress"
        app.post("/api/v3/notification", schema)
        check(True, f"{name} webhook to the plugin")
    seerr = seerr_admin()
    cfg = seerr.get("/api/v1/settings/notifications/webhook")
    cfg["enabled"] = True
    cfg["types"] = 2 + 4 + 8 + 16 + 64 + 128  # pending, approved, available, failed, declined, auto-approved
    cfg["options"] = dict(cfg["options"], webhookUrl=hook + "seerr", authHeader=f"Bearer {secret}")
    seerr.post("/api/v1/settings/notifications/webhook", cfg)
    check(True, "seerr webhook to the plugin")

    print(f"\n{len(failures)} failure(s)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
