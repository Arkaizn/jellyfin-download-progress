"""Shared helpers for the throwaway test stack: credentials, HTTP clients for Jellyfin, Seerr and arr apps.

Only for the Docker test stack in test/stack. Credentials are generated locally into test/stack/.env
(gitignored) and never belong to a real server.
"""
from __future__ import annotations

import http.cookiejar
import json
import os
import re
import secrets
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

STACK_DIR = Path(__file__).resolve().parent.parent
ENV_FILE = STACK_DIR / ".env"
DATA_DIR = STACK_DIR / "data"

JELLYFIN = os.environ.get("JDP_JELLYFIN", "http://localhost:18096")
SEERR = os.environ.get("JDP_SEERR", "http://localhost:18055")
RADARR = os.environ.get("JDP_RADARR", "http://localhost:18878")
SONARR = os.environ.get("JDP_SONARR", "http://localhost:18989")
CATCHER = os.environ.get("JDP_CATCHER", "http://localhost:18099")
SABNZBD = os.environ.get("JDP_SABNZBD", "http://localhost:18085")
QBITTORRENT = os.environ.get("JDP_QBITTORRENT", "http://localhost:18086")
FAKES = os.environ.get("JDP_FAKES", "http://localhost:18180")

# One device per script run: Jellyfin keeps one token per user and device, so scripts running side by side would
# otherwise sign each other out.
AUTH_CLIENT = f'MediaBrowser Client="jdp-test", Device="script", DeviceId="jdp-test-script-{os.getpid()}", Version="1.0"'


def load_env() -> dict[str, str]:
    env: dict[str, str] = {}
    if ENV_FILE.exists():
        for line in ENV_FILE.read_text().splitlines():
            if "=" in line and not line.startswith("#"):
                k, v = line.split("=", 1)
                env[k.strip()] = v.strip()
    return env


def ensure_env() -> dict[str, str]:
    """Create throwaway test credentials once; keep them stable across runs."""
    env = load_env()
    defaults = {
        "PUID": str(os.getuid()),
        "PGID": str(os.getgid()),
        "JF_ADMIN_USER": "jdpadmin",
        "JF_ADMIN_PASS": secrets.token_urlsafe(12),
        "JF_USER1": "alice",
        "JF_USER1_PASS": secrets.token_urlsafe(12),
        "JF_USER2": "bob",
        "JF_USER2_PASS": secrets.token_urlsafe(12),
        "QBIT_USER": "admin",
        "QBIT_PASS": secrets.token_urlsafe(12),
        "SAB_API_KEY": secrets.token_hex(16),
        "SAB_NZB_KEY": secrets.token_hex(16),
    }
    changed = False
    for k, v in defaults.items():
        if k not in env:
            env[k] = v
            changed = True
    if changed:
        ENV_FILE.write_text("# Throwaway credentials for the local test stack only.\n" +
                            "".join(f"{k}={v}\n" for k, v in env.items()))
        ENV_FILE.chmod(0o600)
    return env


def save_env(updates: dict[str, str]) -> dict[str, str]:
    env = load_env()
    env.update(updates)
    ENV_FILE.write_text("# Throwaway credentials for the local test stack only.\n" +
                        "".join(f"{k}={v}\n" for k, v in env.items()))
    ENV_FILE.chmod(0o600)
    return env


class HttpError(Exception):
    def __init__(self, status: int, body: str, url: str):
        super().__init__(f"HTTP {status} for {url}: {body[:300]}")
        self.status = status
        self.body = body


class Client:
    def __init__(self, base: str, headers: dict[str, str] | None = None, cookies: bool = False):
        self.base = base.rstrip("/")
        self.headers = headers or {}
        handlers = []
        if cookies:
            handlers.append(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar()))
        self.opener = urllib.request.build_opener(*handlers)

    def call(self, method: str, path: str, body=None, params: dict | None = None, raw: bool = False,
             timeout: float = 60):
        url = self.base + path
        if params:
            url += ("&" if "?" in url else "?") + urllib.parse.urlencode(params, doseq=True, quote_via=urllib.parse.quote)
        data = None
        headers = dict(self.headers)
        if body is not None:
            data = json.dumps(body).encode()
            headers["Content-Type"] = "application/json"
        for attempt in range(5):
            req = urllib.request.Request(url, data=data, method=method, headers=headers)
            try:
                with self.opener.open(req, timeout=timeout) as resp:
                    payload = resp.read()
                break
            except urllib.error.HTTPError as e:
                if e.code == 503 and attempt < 4:  # server still starting
                    time.sleep(2)
                    continue
                raise HttpError(e.code, e.read().decode("utf-8", "replace"), path) from None
            except (ConnectionResetError, ConnectionRefusedError, urllib.error.URLError):
                if attempt == 4:
                    raise
                time.sleep(2)
        if raw:
            return payload
        if not payload:
            return None
        try:
            return json.loads(payload)
        except json.JSONDecodeError:
            return payload.decode("utf-8", "replace")

    def post_form(self, path: str, fields: dict, timeout: float = 60) -> bytes:
        data = urllib.parse.urlencode(fields).encode()
        headers = dict(self.headers, **{"Content-Type": "application/x-www-form-urlencoded"})
        req = urllib.request.Request(self.base + path, data=data, method="POST", headers=headers)
        try:
            with self.opener.open(req, timeout=timeout) as resp:
                return resp.read()
        except urllib.error.HTTPError as e:
            raise HttpError(e.code, e.read().decode("utf-8", "replace"), path) from None

    def get(self, path, **kw):
        return self.call("GET", path, **kw)

    def post(self, path, body=None, **kw):
        return self.call("POST", path, body=body, **kw)

    def put(self, path, body=None, **kw):
        return self.call("PUT", path, body=body, **kw)

    def delete(self, path, **kw):
        return self.call("DELETE", path, **kw)


def wait_for(fn, what: str, timeout: float = 120, interval: float = 1.0):
    deadline = time.time() + timeout
    last = None
    while time.time() < deadline:
        try:
            result = fn()
            if result:
                return result
        except Exception as e:  # noqa: BLE001 - retry until timeout
            last = e
        time.sleep(interval)
    raise TimeoutError(f"timed out waiting for {what}" + (f" (last error: {last})" if last else ""))


def jellyfin_login(user: str, password: str) -> Client:
    anon = Client(JELLYFIN, {"Authorization": AUTH_CLIENT})
    res = anon.post("/Users/AuthenticateByName", {"Username": user, "Pw": password})
    token = res["AccessToken"]
    c = Client(JELLYFIN, {"Authorization": AUTH_CLIENT + f', Token="{token}"'})
    c.user_id = res["User"]["Id"]  # type: ignore[attr-defined]
    return c


def jellyfin_admin() -> Client:
    env = load_env()
    return jellyfin_login(env["JF_ADMIN_USER"], env["JF_ADMIN_PASS"])


def arr_api_key(app: str) -> str:
    text = (DATA_DIR / app / "config.xml").read_text()
    m = re.search(r"<ApiKey>([^<]+)</ApiKey>", text)
    if not m:
        raise RuntimeError(f"no ApiKey in {app} config.xml")
    return m.group(1)


def radarr() -> Client:
    return Client(RADARR, {"X-Api-Key": arr_api_key("radarr")})


def sonarr() -> Client:
    return Client(SONARR, {"X-Api-Key": arr_api_key("sonarr")})


def seerr_login(user: str, password: str) -> Client:
    c = Client(SEERR, cookies=True)
    c.post("/api/v1/auth/jellyfin", {"username": user, "password": password})
    return c


def seerr_admin() -> Client:
    env = load_env()
    return seerr_login(env["JF_ADMIN_USER"], env["JF_ADMIN_PASS"])


def catcher() -> Client:
    return Client(CATCHER)


def sab(mode: str, **params):
    """Call the SABnzbd API of the test stack (key from .env)."""
    env = load_env()
    c = Client(SABNZBD)
    return c.get("/api", params={"mode": mode, "output": "json", "apikey": env["SAB_API_KEY"], **params})


def qbit() -> Client:
    env = load_env()
    c = Client(QBITTORRENT, {"Referer": QBITTORRENT}, cookies=True)
    data = urllib.parse.urlencode({"username": env["QBIT_USER"], "password": env["QBIT_PASS"]}).encode()
    req = urllib.request.Request(QBITTORRENT + "/api/v2/auth/login", data=data, headers={"Referer": QBITTORRENT})
    with c.opener.open(req, timeout=30) as resp:  # qBittorrent 5 answers 204, older versions "Ok."
        if resp.status != 204 and resp.read().strip() != b"Ok.":
            raise RuntimeError("qBittorrent login failed")
    return c


def fakes() -> Client:
    return Client(FAKES)
