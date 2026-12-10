"""Shared paths and the release catalog."""
from __future__ import annotations

import fcntl
import hashlib
import json
import os
from contextlib import contextmanager
from pathlib import Path

DATA = Path(os.environ.get("JDP_FAKES_DATA", "/fakes-data"))
ARTICLES = DATA / "articles"
NZBS = DATA / "nzb"
TORRENTS = DATA / "torrents"
SEED = DATA / "seed"
CATALOG = DATA / "releases.json"
PUBLIC_HOST = os.environ.get("JDP_FAKES_HOST", "fakes")
HTTP_PORT = 8080
NNTP_PORT = 1119
TRACKER_PORT = 6969


def article_path(message_id: str) -> Path:
    mid = message_id.strip().strip("<>")
    return ARTICLES / hashlib.sha1(mid.encode()).hexdigest()


@contextmanager
def catalog_lock():
    DATA.mkdir(parents=True, exist_ok=True)
    with open(DATA / ".catalog.lock", "w") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX)
        yield


def load_catalog() -> list[dict]:
    if not CATALOG.exists():
        return []
    return json.loads(CATALOG.read_text())


def save_catalog(items: list[dict]) -> None:
    tmp = CATALOG.with_suffix(".tmp")
    tmp.write_text(json.dumps(items, indent=2))
    tmp.replace(CATALOG)
