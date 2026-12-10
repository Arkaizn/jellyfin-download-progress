"""Wire up the throwaway test stack: Jellyfin wizard, libraries, users, Radarr/Sonarr root folders, Seerr.

Run from the repo root:  python3 -I test/stack/bootstrap.py
Idempotent enough to re-run after a partial failure.
"""
from __future__ import annotations

import base64
import hashlib
import os
import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent / "lib"))

from stack import (  # noqa: E402
    AUTH_CLIENT, CATCHER, DATA_DIR, JELLYFIN, Client, HttpError, arr_api_key, ensure_env, jellyfin_admin,
    jellyfin_login, qbit, radarr, sab, save_env, seerr_admin, sonarr, wait_for,
)

STACK = Path(__file__).resolve().parent

LIBRARIES = [
    # name, collection type, path inside the containers
    ("Movies", "movies", "/data/movies"),
    ("Anime Movies", "movies", "/data/anime-movies"),
    ("Shows", "tvshows", "/data/shows"),
    ("Anime Shows", "tvshows", "/data/anime-shows"),
]


def log(msg: str) -> None:
    print(f"[bootstrap] {msg}", flush=True)


def jellyfin_wizard(env: dict[str, str]) -> None:
    anon = Client(JELLYFIN, {"Authorization": AUTH_CLIENT})
    info = wait_for(lambda: anon.get("/System/Info/Public"), "Jellyfin")
    if info.get("StartupWizardCompleted"):
        log("Jellyfin wizard already done")
        return
    anon.post("/Startup/Configuration", {"UICulture": "en-US", "MetadataCountryCode": "US",
                                         "PreferredMetadataLanguage": "en"})
    anon.get("/Startup/User")
    anon.post("/Startup/User", {"Name": env["JF_ADMIN_USER"], "Password": env["JF_ADMIN_PASS"]})
    anon.post("/Startup/RemoteAccess", {"EnableRemoteAccess": True})
    anon.post("/Startup/Complete")
    log("Jellyfin wizard completed")


def jellyfin_setup(env: dict[str, str]) -> str:
    # Jellyfin skips empty library folders during a scan ("inaccessible or empty"), and a folder it
    # skipped is unknown to later path-based refreshes. Keep every root non-empty.
    for sub in ("movies", "anime-movies", "shows", "anime-shows", "placeholders/movies",
                "placeholders/shows", "downloads"):
        d = DATA_DIR / "media" / sub
        d.mkdir(parents=True, exist_ok=True)
        (d / ".jdp-keep").write_text("Keeps this library folder non-empty so Jellyfin registers it.\n")
    jf = wait_for(lambda: jellyfin_admin(), "Jellyfin admin login")
    existing = {f["Name"] for f in jf.get("/Library/VirtualFolders")}
    for name, ctype, path in LIBRARIES:
        if name in existing:
            continue
        jf.post("/Library/VirtualFolders",
                {"LibraryOptions": {
                    "EnableRealtimeMonitor": False,  # refreshes in tests must come from explicit calls
                    "PathInfos": [{"Path": path}],
                    "EnableInternetProviders": True,
                    "SaveLocalMetadata": False,
                }},
                params={"name": name, "collectionType": ctype, "refreshLibrary": "false"})
        log(f"library {name} -> {path}")

    users = {u["Name"] for u in jf.get("/Users")}
    for key in ("JF_USER1", "JF_USER2"):
        if env[key] not in users:
            jf.post("/Users/New", {"Name": env[key], "Password": env[key + "_PASS"]})
            log(f"user {env[key]}")

    keys = jf.get("/Auth/Keys")["Items"]
    seerr_key = next((k["AccessToken"] for k in keys if k.get("AppName") == "seerr"), None)
    if not seerr_key:
        jf.post("/Auth/Keys", params={"app": "seerr"})
        keys = jf.get("/Auth/Keys")["Items"]
        seerr_key = next(k["AccessToken"] for k in keys if k.get("AppName") == "seerr")
    return seerr_key


def arr_setup() -> None:
    for name, client_fn, roots in (("radarr", radarr, ["/media/movies", "/media/anime-movies"]),
                                   ("sonarr", sonarr, ["/media/shows", "/media/anime-shows"])):
        arr = wait_for(lambda: client_fn().get("/api/v3/system/status") and client_fn(), name)
        have = {r["path"].rstrip("/") for r in arr.get("/api/v3/rootfolder")}
        for root in roots:
            if root not in have:
                arr.post("/api/v3/rootfolder", {"path": root})
                log(f"{name} root folder {root}")
        # Generated test films are tiny; let every size pass the quality size limits.
        defs = arr.get("/api/v3/qualitydefinition")
        if any(d.get("minSize") for d in defs):
            for d in defs:
                d["minSize"] = 0
                d["preferredSize"] = None
                d["maxSize"] = None
            arr.put("/api/v3/qualitydefinition/update", defs)
            log(f"{name} quality size limits removed")


def seerr_setup(env: dict[str, str], jf_key: str) -> None:
    public = wait_for(lambda: Client("http://localhost:18055").get("/api/v1/settings/public"), "Seerr")
    anon = Client("http://localhost:18055", cookies=True)
    if not public.get("initialized"):
        try:
            anon.post("/api/v1/auth/jellyfin", {
                "username": env["JF_ADMIN_USER"], "password": env["JF_ADMIN_PASS"],
                "hostname": "jellyfin", "port": 8096, "useSsl": False, "urlBase": "",
                "email": "admin@example.invalid", "serverType": 2,
            })
        except HttpError as e:
            if e.status != 500:
                raise
        log("Seerr admin created")
    s = seerr_admin()
    s.post("/api/v1/settings/jellyfin", {"apiKey": jf_key, "ip": "jellyfin", "port": 8096,
                                          "useSsl": False, "urlBase": "",
                                          "externalHostname": "http://localhost:18096"})
    s.post("/api/v1/settings/jellyfin/library/sync")
    libs = s.get("/api/v1/settings/jellyfin/library")
    for lib in libs:
        if not lib.get("enabled"):
            s.put(f"/api/v1/settings/jellyfin/library/{lib['id']}", {"enabled": True})
    log(f"Seerr libraries enabled: {[l['name'] for l in libs]}")

    r = radarr()
    rprofiles = r.get("/api/v3/qualityprofile")
    rp = next((p for p in rprofiles if p["name"] == "Any"), rprofiles[0])
    if not s.get("/api/v1/settings/radarr"):
        s.post("/api/v1/settings/radarr", {
            "name": "Radarr", "hostname": "radarr", "port": 7878, "apiKey": arr_api_key("radarr"),
            "useSsl": False, "baseUrl": "", "activeProfileId": rp["id"], "activeProfileName": rp["name"],
            "activeDirectory": "/media/movies", "tags": [], "is4k": False, "isDefault": True,
            "externalUrl": "", "syncEnabled": True, "preventSearch": False, "tagRequests": False,
            "overrideRule": [], "minimumAvailability": "released",
        })
        log("Seerr -> Radarr")
    so = sonarr()
    sprofiles = so.get("/api/v3/qualityprofile")
    sp = next((p for p in sprofiles if p["name"] == "Any"), sprofiles[0])
    if not s.get("/api/v1/settings/sonarr"):
        s.post("/api/v1/settings/sonarr", {
            "name": "Sonarr", "hostname": "sonarr", "port": 8989, "apiKey": arr_api_key("sonarr"),
            "useSsl": False, "baseUrl": "", "activeProfileId": sp["id"], "activeProfileName": sp["name"],
            "activeDirectory": "/media/shows", "activeAnimeProfileId": sp["id"],
            "activeAnimeProfileName": sp["name"], "activeAnimeDirectory": "/media/anime-shows",
            "tags": [], "animeTags": [], "is4k": False, "isDefault": True, "externalUrl": "",
            "syncEnabled": True, "preventSearch": False, "tagRequests": False, "overrideRule": [],
            "seriesType": "standard", "animeSeriesType": "anime", "enableSeasonFolders": True,
            "monitorNewItems": "none",
        })
        log("Seerr -> Sonarr")

    # Import the normal Jellyfin users so they can request.
    jf_users = s.get("/api/v1/settings/jellyfin/users")
    seerr_users = {u.get("jellyfinUsername") for u in s.get("/api/v1/user", params={"take": 100})["results"]}
    to_import = [u["id"] for u in jf_users if u["username"] in (env["JF_USER1"], env["JF_USER2"])
                 and u["username"] not in seerr_users]
    if to_import:
        s.post("/api/v1/user/import-from-jellyfin", {"jellyfinUserIds": to_import})
        log(f"Seerr imported {len(to_import)} users")

    # Webhook notifications to the catcher, all types, so MEDIA_AVAILABLE can be observed.
    hook = s.get("/api/v1/settings/notifications/webhook")
    hook["enabled"] = True
    hook["types"] = 2 + 4 + 8 + 16 + 64 + 128
    hook["options"]["webhookUrl"] = "http://catcher:8000/seerr"
    s.post("/api/v1/settings/notifications/webhook", hook)

    if not s.get("/api/v1/settings/public").get("initialized"):
        s.post("/api/v1/settings/initialize")
    log("Seerr initialized")


def qbit_conf(password: str, save_path: str, port: int) -> str:
    salt = os.urandom(16)
    digest = hashlib.pbkdf2_hmac("sha512", password.encode(), salt, 100000, 64)
    pbkdf2 = f"@ByteArray({base64.b64encode(salt).decode()}:{base64.b64encode(digest).decode()})"
    return f"""[BitTorrent]
Session\\DefaultSavePath={save_path}
Session\\Port={port}
Session\\TempPathEnabled=false
Session\\QueueingSystemEnabled=false
Session\\DHTEnabled=false
Session\\LSDEnabled=false
Session\\PeXEnabled=false
Session\\AnonymousModeEnabled=false

[LegalNotice]
Accepted=true

[Preferences]
Connection\\PortRangeMin={port}
Downloads\\SavePath={save_path}
WebUI\\Port=8080
WebUI\\Username=admin
WebUI\\Password_PBKDF2="{pbkdf2}"
WebUI\\HostHeaderValidation=false
WebUI\\CSRFProtection=false
WebUI\\LocalHostAuth=true
"""


def sab_ini(env: dict[str, str]) -> str:
    return f"""__version__ = 19
__encoding__ = utf-8
[misc]
api_key = {env["SAB_API_KEY"]}
nzb_key = {env["SAB_NZB_KEY"]}
host_whitelist = sabnzbd, localhost
download_dir = /media/downloads/usenet/incomplete
complete_dir = /media/downloads/usenet/complete
direct_unpack = 0
pause_on_post_processing = 0
[servers]
[[fakes]]
name = fakes
displayname = fakes
host = fakes
port = 1119
timeout = 30
username = test
password = test
connections = 4
ssl = 0
enable = 1
optional = 0
retention = 0
[categories]
[[*]]
name = *
order = 0
pp = 3
script = None
dir = ""
priority = 0
[[movies]]
name = movies
order = 1
pp = ""
script = Default
dir = movies
priority = -100
[[tv]]
name = tv
order = 2
pp = ""
script = Default
dir = tv
priority = -100
"""


def prepare_download_stack(env: dict[str, str]) -> None:
    """Pre-seed configs for SABnzbd and both qBittorrents, then start them (and build the fakes)."""
    for sub in ("downloads/usenet/incomplete", "downloads/usenet/complete", "downloads/torrents"):
        (DATA_DIR / "media" / sub).mkdir(parents=True, exist_ok=True)
    for name, save, port in (("qbittorrent", "/media/downloads/torrents", 6882),
                             ("seeder", "/fakes-data/seed", 6881)):
        conf = DATA_DIR / name / "qBittorrent" / "qBittorrent.conf"
        if not conf.exists():
            conf.parent.mkdir(parents=True, exist_ok=True)
            conf.write_text(qbit_conf(env["QBIT_PASS"], save, port))
            log(f"{name} config written")
    ini = DATA_DIR / "sabnzbd" / "sabnzbd.ini"
    if not ini.exists():
        ini.parent.mkdir(parents=True, exist_ok=True)
        ini.write_text(sab_ini(env))
        log("sabnzbd.ini written")
    (DATA_DIR / "fakes").mkdir(parents=True, exist_ok=True)
    subprocess.run(["docker", "compose", "up", "-d", "--build", "fakes", "seeder", "sabnzbd", "qbittorrent"],
                   cwd=STACK, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    wait_for(lambda: sab("version"), "SABnzbd", timeout=120)
    wait_for(lambda: qbit(), "qBittorrent", timeout=120)
    log("download stack up")


def arr_add(arr, kind: str, implementation: str, name: str, values: dict, extra: dict | None = None) -> None:
    existing = {x["name"] for x in arr.get(f"/api/v3/{kind}")}
    if name in existing:
        return
    schema = next(x for x in arr.get(f"/api/v3/{kind}/schema") if x["implementation"] == implementation)
    for field in schema["fields"]:
        if field["name"] in values:
            field["value"] = values[field["name"]]
    schema["name"] = name
    if kind == "notification":
        for k in list(schema):
            if k.startswith("on") and isinstance(schema[k], bool) and schema.get("supports" + k[0].upper() + k[1:], True):
                schema[k] = True
    else:
        schema["enable"] = True
    if kind == "indexer":
        schema["enableRss"] = schema["enableAutomaticSearch"] = schema["enableInteractiveSearch"] = True
    schema.update(extra or {})
    arr.post(f"/api/v3/{kind}", schema, params={"forceSave": "true"})


def arr_download_setup(env: dict[str, str]) -> None:
    for app, client_fn, cat_field, cat in (("radarr", radarr, "movieCategory", "movies"),
                                           ("sonarr", sonarr, "tvCategory", "tv")):
        arr = client_fn()
        arr_add(arr, "downloadclient", "Sabnzbd", "SABnzbd",
                {"host": "sabnzbd", "port": 8080, "apiKey": env["SAB_API_KEY"], cat_field: cat})
        arr_add(arr, "downloadclient", "QBittorrent", "qBittorrent",
                {"host": "qbittorrent", "port": 8080, "username": env["QBIT_USER"],
                 "password": env["QBIT_PASS"], cat_field: app})
        cats = [2000, 2040, 2045] if app == "radarr" else [5000, 5030, 5040]
        arr_add(arr, "indexer", "Newznab", "Fake Usenet",
                {"baseUrl": "http://fakes:8080/newznab", "apiPath": "/api", "apiKey": "test", "categories": cats})
        arr_add(arr, "indexer", "Torznab", "Fake Torrents",
                {"baseUrl": "http://fakes:8080/torznab", "apiPath": "/api", "apiKey": "test", "categories": cats,
                 "minimumSeeders": 1})
        arr_add(arr, "notification", "Webhook", "Catcher",
                {"url": f"http://catcher:8000/{app}", "method": 1})
        log(f"{app}: download clients, indexers, webhook")


def main() -> None:
    env = ensure_env()
    jellyfin_wizard(env)
    jf_key = jellyfin_setup(env)
    arr_setup()
    seerr_setup(env, jf_key)
    prepare_download_stack(env)
    arr_download_setup(env)
    save_env({"CATCHER": CATCHER})
    # Smoke check: the normal user can log in to Jellyfin.
    jellyfin_login(env["JF_USER1"], env["JF_USER1_PASS"])
    log("done")


if __name__ == "__main__":
    main()
