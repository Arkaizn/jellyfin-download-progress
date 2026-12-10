"""Fake indexer (Newznab at /newznab/api, Torznab at /torznab/api), NNTP server and torrent tracker.

Only releases marked "visible" in the catalog are returned by searches, so a test decides when a
title "is released". Admin endpoints (no auth, test stack only):
  GET  /_catalog                 list releases
  POST /_catalog/<id>/visible    {"visible": true|false}
  GET  /_stats                   request counters (used to prove the plugin does not poll when idle)
"""
from __future__ import annotations

import email.utils
import json
import socket
import socketserver
import threading
import time
import urllib.parse
from collections import Counter
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from xml.sax.saxutils import escape

from .bencode import bencode
from .common import (
    HTTP_PORT, NNTP_PORT, NZBS, PUBLIC_HOST, TORRENTS, TRACKER_PORT, article_path, catalog_lock,
    load_catalog, save_catalog,
)

STATS: Counter = Counter()
PEERS: dict[bytes, dict[bytes, tuple[str, int, float]]] = {}
PEERS_LOCK = threading.Lock()

CANARY = {"visible": True, "size": 1048576, "infohash": "0" * 40, "published": 0}
MOVIE_CATS = "2000,2040,2045"
TV_CATS = "5000,5030,5040"


# --------------------------------------------------------------------------- indexer

def caps_xml() -> str:
    return ("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<caps>"
            "<server title=\"jdp fake indexer\"/>"
            "<limits max=\"100\" default=\"100\"/>"
            "<searching>"
            "<search available=\"yes\" supportedParams=\"q\"/>"
            "<tv-search available=\"yes\" supportedParams=\"q,season,ep,tvdbid\"/>"
            "<movie-search available=\"yes\" supportedParams=\"q,imdbid,tmdbid\"/>"
            "</searching>"
            "<categories>"
            "<category id=\"2000\" name=\"Movies\"><subcat id=\"2040\" name=\"HD\"/><subcat id=\"2045\" name=\"UHD\"/></category>"
            "<category id=\"5000\" name=\"TV\"><subcat id=\"5030\" name=\"SD\"/><subcat id=\"5040\" name=\"HD\"/></category>"
            "</categories></caps>")


def matches(rel: dict, q: dict[str, str], kind: str) -> bool:
    if rel["kind"] != kind or not rel.get("visible"):
        return False
    t = q.get("t", "search")
    if t == "movie" and rel["media"] != "movie":
        return False
    if t == "tvsearch" and rel["media"] != "tv":
        return False
    if q.get("imdbid") and rel.get("imdbid") and q["imdbid"].lstrip("t") != rel["imdbid"].lstrip("t"):
        return False
    if q.get("tmdbid") and str(q["tmdbid"]) != str(rel.get("tmdbid")):
        return False
    if q.get("tvdbid") and str(q["tvdbid"]) != str(rel.get("tvdbid")):
        return False
    if q.get("season") and str(int(q["season"])) != str(rel.get("season")):
        return False
    if q.get("ep") and rel.get("episode") is not None and str(int(q["ep"])) != str(rel.get("episode")):
        return False
    if q.get("ep") and rel.get("episode") is None:
        return False
    if q.get("q"):
        words = q["q"].lower().replace(".", " ").split()
        title = rel["title"].lower().replace(".", " ")
        if not all(w in title for w in words):
            return False
    return True


def item_xml(rel: dict, kind: str) -> str:
    base = f"http://{PUBLIC_HOST}:{HTTP_PORT}"
    ext = "nzb" if kind == "nzb" else "torrent"
    link = f"{base}/get/{rel['id']}.{ext}"
    mime = "application/x-nzb" if kind == "nzb" else "application/x-bittorrent"
    cat = "2040" if rel["media"] == "movie" else "5040"
    ns = "newznab" if kind == "nzb" else "torznab"
    attrs = [("category", cat), ("size", rel["size"])]
    for key in ("imdbid", "tmdbid", "tvdbid", "season", "episode"):
        if rel.get(key) not in (None, ""):
            val = rel[key]
            if key == "imdbid":
                val = str(val).lstrip("t")
            if key == "season":
                val = f"S{int(val):02d}"
            if key == "episode":
                val = f"E{int(val):02d}"
            attrs.append((key, val))
    if kind == "torrent":
        attrs += [("seeders", 10), ("peers", 11), ("infohash", rel["infohash"]),
                  ("downloadvolumefactor", 1), ("uploadvolumefactor", 1)]
    pub = email.utils.formatdate(rel.get("published", time.time() - 3600), usegmt=True)
    attr_xml = "".join(f"<{ns}:attr name=\"{k}\" value=\"{escape(str(v))}\"/>" for k, v in attrs)
    return (f"<item><title>{escape(rel['title'])}</title><guid isPermaLink=\"false\">{rel['id']}</guid>"
            f"<link>{escape(link)}</link><comments>{escape(base)}/details/{rel['id']}</comments>"
            f"<pubDate>{pub}</pubDate><category>{cat}</category><size>{rel['size']}</size>"
            f"<enclosure url=\"{escape(link)}\" length=\"{rel['size']}\" type=\"{mime}\"/>{attr_xml}</item>")


def results_xml(items: list[dict], kind: str) -> str:
    ns = ("xmlns:newznab=\"http://www.newznab.com/DTD/2010/feeds/attributes/\"" if kind == "nzb"
          else "xmlns:torznab=\"http://torznab.com/schemas/2015/feed\"")
    body = "".join(item_xml(r, kind) for r in items)
    return (f"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<rss version=\"2.0\" {ns}><channel>"
            f"<title>jdp fake indexer</title>"
            f"<{'newznab' if kind == 'nzb' else 'torznab'}:response offset=\"0\" total=\"{len(items)}\"/>"
            f"{body}</channel></rss>")


class HttpHandler(BaseHTTPRequestHandler):
    def _send(self, code: int, body: bytes, ctype: str = "application/xml") -> None:
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self) -> None:  # noqa: N802
        url = urllib.parse.urlsplit(self.path)
        q = {k: v[-1] for k, v in urllib.parse.parse_qs(url.query).items()}
        parts = url.path.strip("/").split("/")
        if parts[0] in ("newznab", "torznab"):
            kind = "nzb" if parts[0] == "newznab" else "torrent"
            STATS[f"{parts[0]}:{q.get('t', 'search')}"] += 1
            if q.get("t") == "caps":
                return self._send(200, caps_xml().encode())
            items = [r for r in load_catalog() if matches(r, q, kind)]
            if not any(q.get(k) for k in ("q", "imdbid", "tmdbid", "tvdbid")):
                # RSS / connection test: one canary per media type that matches no real title.
                items += [dict(CANARY, id=f"canary-{m}-{kind}", media=m, kind=kind,
                               title=f"JDP.Canary.{'Movie.1901' if m == 'movie' else 'Show.S01E01'}.1080p.WEB-DL.x264-JDPTEST")
                          for m in ("movie", "tv")]
            return self._send(200, results_xml(items, kind).encode())
        if parts[0] == "get" and len(parts) == 2:
            rid, _, ext = parts[1].rpartition(".")
            STATS[f"get:{ext}"] += 1
            path = (NZBS if ext == "nzb" else TORRENTS) / f"{rid}.{ext}"
            if not path.exists():
                return self._send(404, b"not found", "text/plain")
            ctype = "application/x-nzb" if ext == "nzb" else "application/x-bittorrent"
            return self._send(200, path.read_bytes(), ctype)
        if url.path == "/_catalog":
            return self._send(200, json.dumps(load_catalog()).encode(), "application/json")
        if url.path == "/_stats":
            return self._send(200, json.dumps(dict(STATS)).encode(), "application/json")
        if url.path == "/announce":
            return self.announce(url.query)
        self._send(404, b"not found", "text/plain")

    def do_POST(self) -> None:  # noqa: N802
        parts = self.path.strip("/").split("/")
        length = int(self.headers.get("Content-Length") or 0)
        body = json.loads(self.rfile.read(length) or b"{}")
        if len(parts) == 3 and parts[0] == "_catalog" and parts[2] == "visible":
            with catalog_lock():
                items = load_catalog()
                for r in items:
                    if r["id"] == parts[1]:
                        r["visible"] = bool(body.get("visible"))
                        r["published"] = time.time()
                save_catalog(items)
            return self._send(200, b"{}", "application/json")
        if self.path == "/_stats/reset":
            STATS.clear()
            return self._send(200, b"{}", "application/json")
        self._send(404, b"not found", "text/plain")

    # ----------------------------------------------------------------------- tracker
    def announce(self, query: str) -> None:
        raw = urllib.parse.parse_qs(query, encoding="latin-1")
        info_hash = raw["info_hash"][0].encode("latin-1")
        peer_id = raw["peer_id"][0].encode("latin-1")
        port = int(raw["port"][0])
        event = raw.get("event", [""])[0]
        ip = self.client_address[0]
        STATS["tracker:announce"] += 1
        with PEERS_LOCK:
            swarm = PEERS.setdefault(info_hash, {})
            now = time.time()
            if event == "stopped":
                swarm.pop(peer_id, None)
            else:
                swarm[peer_id] = (ip, port, now)
            for pid in [p for p, (_, _, t) in swarm.items() if now - t > 300]:
                swarm.pop(pid, None)
            others = [(pip, pport) for pid, (pip, pport, _) in swarm.items() if pid != peer_id]
        compact = b"".join(socket.inet_aton(pip) + pport.to_bytes(2, "big") for pip, pport in others)
        body = bencode({b"interval": 15, b"min interval": 5, b"peers": compact,
                        b"complete": len(others), b"incomplete": 0})
        self._send(200, body, "text/plain")

    def log_message(self, *args) -> None:
        pass


class TrackerHandler(HttpHandler):
    pass


# --------------------------------------------------------------------------- NNTP

class NntpHandler(socketserver.StreamRequestHandler):
    def send(self, line: str) -> None:
        self.wfile.write(line.encode("latin-1") + b"\r\n")

    def send_block(self, header: str, payload: bytes) -> None:
        self.wfile.write(header.encode() + b"\r\n")
        for line in payload.split(b"\r\n"):
            if line.startswith(b"."):
                line = b"." + line
            self.wfile.write(line + b"\r\n")
        self.wfile.write(b".\r\n")

    def handle(self) -> None:
        STATS["nntp:connect"] += 1
        self.send("200 jdp fake nntp ready (posting not allowed)")
        group = "alt.binaries.test"
        while True:
            raw = self.rfile.readline()
            if not raw:
                return
            line = raw.decode("latin-1").strip()
            if not line:
                continue
            cmd, _, arg = line.partition(" ")
            cmd = cmd.upper()
            if cmd == "QUIT":
                self.send("205 bye")
                return
            if cmd == "CAPABILITIES":
                self.send("101 Capability list:")
                for c in ("VERSION 2", "READER", "AUTHINFO USER"):
                    self.send(c)
                self.send(".")
            elif cmd == "MODE":
                self.send("201 reader mode, posting not allowed")
            elif cmd == "AUTHINFO":
                sub = arg.split(" ", 1)[0].upper()
                self.send("381 password required" if sub == "USER" else "281 authentication accepted")
            elif cmd == "GROUP":
                group = arg or group
                self.send(f"211 1 1 1 {group}")
            elif cmd == "DATE":
                self.send("111 " + time.strftime("%Y%m%d%H%M%S", time.gmtime()))
            elif cmd in ("BODY", "ARTICLE", "STAT", "HEAD"):
                mid = arg.strip()
                path = article_path(mid)
                STATS[f"nntp:{cmd.lower()}"] += 1
                if not path.exists():
                    STATS["nntp:missing"] += 1
                    self.send("430 no such article")
                    continue
                if cmd == "STAT":
                    self.send(f"223 0 {mid}")
                    continue
                body = path.read_bytes()
                headers = (f"From: jdp@test.invalid\r\nNewsgroups: {group}\r\nSubject: test\r\n"
                           f"Message-ID: {mid}\r\n").encode()
                if cmd == "HEAD":
                    self.send_block(f"221 0 {mid}", headers.rstrip(b"\r\n"))
                elif cmd == "BODY":
                    self.send_block(f"222 0 {mid}", body)
                else:
                    self.send_block(f"220 0 {mid}", headers + b"\r\n" + body)
            else:
                self.send("500 unknown command")


class ThreadingTcp(socketserver.ThreadingMixIn, socketserver.TCPServer):
    daemon_threads = True
    allow_reuse_address = True


def main() -> None:
    for d in (NZBS, TORRENTS):
        d.mkdir(parents=True, exist_ok=True)
    http = ThreadingHTTPServer(("0.0.0.0", HTTP_PORT), HttpHandler)
    tracker = ThreadingHTTPServer(("0.0.0.0", TRACKER_PORT), TrackerHandler)
    nntp = ThreadingTcp(("0.0.0.0", NNTP_PORT), NntpHandler)
    for srv in (tracker, nntp):
        threading.Thread(target=srv.serve_forever, daemon=True).start()
    print(f"fakes: http {HTTP_PORT}, nntp {NNTP_PORT}, tracker {TRACKER_PORT}", flush=True)
    http.serve_forever()


if __name__ == "__main__":
    main()
