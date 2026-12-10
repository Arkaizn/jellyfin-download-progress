"""Create test releases from locally generated video files.

  python -s -m jdpfakes.release add --media movie --title "Sintel" --year 2010 --tmdbid 45745 \
      --imdbid tt1727587 --kind nzb --size-mb 40 [--damage repair|fail] [--hidden]
  python -s -m jdpfakes.release add --media tv --title "Pioneer One" --year 2010 --tvdbid 170551 \
      --season 1 --episode 3 --kind torrent --size-mb 30
  python -s -m jdpfakes.release list

NZB releases are a 7z archive (split into volumes) plus par2 files, posted as yEnc articles into the
fake NNTP store. "--damage repair" removes one article (par2 can repair it), "--damage fail" removes
most of them. Torrent releases are a plain .mkv seeded by the seeder qBittorrent.
"""
from __future__ import annotations

import argparse
import hashlib
import json
import os
import secrets
import shutil
import subprocess
import tempfile
import time
import urllib.parse
import urllib.request
import uuid
import zlib
from pathlib import Path
from xml.sax.saxutils import escape, quoteattr

from .bencode import bencode
from .common import (
    ARTICLES, NZBS, PUBLIC_HOST, SEED, TORRENTS, TRACKER_PORT, article_path, catalog_lock,
    load_catalog, save_catalog,
)

FONT = "/usr/share/fonts/dejavu/DejaVuSans-Bold.ttf"
SEGMENT = 384 * 1024
LINE = 128
SEEDER = os.environ.get("JDP_SEEDER_URL", "http://seeder:8080")


# --------------------------------------------------------------------------- media

def make_video(dest: Path, minutes: int, label: str, size_mb: int) -> None:
    """Film-length video at a tiny bitrate, padded with a random attachment to the wanted size."""
    secs = minutes * 60
    label = label.replace("'", "").replace(":", " ")
    with tempfile.TemporaryDirectory() as tmp:
        pad = Path(tmp) / "pad.bin"
        base = Path(tmp) / "base.mkv"
        subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y",
                        "-f", "lavfi", "-i", f"color=c=0x203040:s=640x360:r=2:d={secs}",
                        "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo",
                        "-vf", f"drawtext=fontfile={FONT}:text='{label}':fontcolor=white:fontsize=32:"
                               "x=(w-text_w)/2:y=(h-text_h)/2",
                        "-t", str(secs), "-c:v", "libx264", "-preset", "ultrafast", "-tune", "stillimage",
                        "-g", "600", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "8k", "-shortest",
                        str(base)], check=True)
        missing = size_mb * 1024 * 1024 - base.stat().st_size
        if missing > 0:
            with open(pad, "wb") as f:
                f.write(os.urandom(missing))  # random: stays the same size inside 7z
            subprocess.run(["ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-i", str(base),
                            "-attach", str(pad), "-metadata:s:t", "mimetype=application/octet-stream",
                            "-c", "copy", str(dest)], check=True)
        else:
            shutil.move(base, dest)


# --------------------------------------------------------------------------- yEnc + NNTP store

def yenc_lines(data: bytes) -> list[bytes]:
    lines, cur = [], bytearray()
    for b in data:
        c = (b + 42) % 256
        if c in (0, 9, 10, 13, 32, 46, 61):
            cur += bytes((61, (c + 64) % 256))
        else:
            cur.append(c)
        if len(cur) >= LINE:
            lines.append(bytes(cur))
            cur = bytearray()
    if cur:
        lines.append(bytes(cur))
    return lines


def post_file(path: Path, release: str) -> tuple[str, list[tuple[str, int]]]:
    """Split a file into yEnc articles in the store. Returns the NZB subject and (message-id, bytes)."""
    data = path.read_bytes()
    total = max(1, (len(data) + SEGMENT - 1) // SEGMENT)
    file_crc = zlib.crc32(data) & 0xFFFFFFFF
    segments = []
    ARTICLES.mkdir(parents=True, exist_ok=True)
    for i in range(total):
        chunk = data[i * SEGMENT:(i + 1) * SEGMENT]
        begin, end = i * SEGMENT + 1, i * SEGMENT + len(chunk)
        body = [f"=ybegin part={i + 1} total={total} line={LINE} size={len(data)} name={path.name}".encode(),
                f"=ypart begin={begin} end={end}".encode(), *yenc_lines(chunk),
                (f"=yend size={len(chunk)} part={i + 1} pcrc32={zlib.crc32(chunk) & 0xFFFFFFFF:08x}"
                 + (f" crc32={file_crc:08x}" if total == 1 else "")).encode()]
        mid = f"{uuid.uuid4().hex}@jdp.test"
        article_path(mid).write_bytes(b"\r\n".join(body))
        segments.append((mid, len(b"\r\n".join(body))))
    subject = f'{release} - "{path.name}" yEnc (1/{total})'
    return subject, segments


def write_nzb(dest: Path, release: str, files: list[tuple[str, list[tuple[str, int]]]]) -> None:
    now = int(time.time())
    out = ['<?xml version="1.0" encoding="UTF-8"?>',
           '<!DOCTYPE nzb PUBLIC "-//newzBin//DTD NZB 1.1//EN" "http://www.newzbin.com/DTD/nzb/nzb-1.1.dtd">',
           '<nzb xmlns="http://www.newzbin.com/DTD/2003/nzb">',
           f'<head><meta type="title">{escape(release)}</meta></head>']
    for subject, segs in files:
        out.append(f'<file poster="jdp &lt;jdp@test.invalid&gt;" date="{now}" subject={quoteattr(subject)}>')
        out.append("<groups><group>alt.binaries.test</group></groups><segments>")
        for n, (mid, size) in enumerate(segs, 1):
            out.append(f'<segment bytes="{size}" number="{n}">{escape(mid)}</segment>')
        out.append("</segments></file>")
    out.append("</nzb>")
    dest.write_text("\n".join(out))


# --------------------------------------------------------------------------- torrents

def make_torrent(path: Path, dest: Path) -> str:
    piece = 256 * 1024
    pieces = bytearray()
    with open(path, "rb") as f:
        while chunk := f.read(piece):
            pieces += hashlib.sha1(chunk).digest()
    info = {"name": path.name, "length": path.stat().st_size, "piece length": piece,
            "pieces": bytes(pieces), "private": 1}
    meta = {"announce": f"http://{PUBLIC_HOST}:{TRACKER_PORT}/announce", "info": info,
            "created by": "jdp fakes", "creation date": int(time.time())}
    dest.write_bytes(bencode(meta))
    return hashlib.sha1(bencode(info)).hexdigest()


def seeder_add(torrent: Path, save_path: str) -> None:
    user, pw = os.environ.get("JDP_QBIT_USER", "admin"), os.environ["JDP_QBIT_PASS"]
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor())
    login = urllib.parse.urlencode({"username": user, "password": pw}).encode()
    with opener.open(urllib.request.Request(f"{SEEDER}/api/v2/auth/login", data=login,
                                            headers={"Referer": SEEDER}), timeout=30) as resp:
        if resp.status != 204 and resp.read().strip() != b"Ok.":  # qBittorrent 5 answers 204
            raise RuntimeError("seeder login failed")
    boundary = secrets.token_hex(16)
    parts = []
    for name, value in (("savepath", save_path), ("skip_checking", "true"), ("paused", "false")):
        parts.append(f"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n".encode())
    parts.append(f"--{boundary}\r\nContent-Disposition: form-data; name=\"torrents\"; filename=\"{torrent.name}\"\r\n"
                 "Content-Type: application/x-bittorrent\r\n\r\n".encode() + torrent.read_bytes() + b"\r\n")
    parts.append(f"--{boundary}--\r\n".encode())
    req = urllib.request.Request(f"{SEEDER}/api/v2/torrents/add", data=b"".join(parts),
                                 headers={"Content-Type": f"multipart/form-data; boundary={boundary}",
                                          "Referer": SEEDER})
    res = opener.open(req, timeout=30).read().strip()
    if res in (b"Ok.", b""):
        return
    if res.startswith(b"{") and json.loads(res).get("failure_count", 1) == 0:  # qBittorrent 5
        return
    raise RuntimeError(f"seeder add failed: {res[:200]!r}")



# --------------------------------------------------------------------------- main

def release_name(a) -> str:
    base = a.title.replace(" ", ".").replace(":", "").replace("'", "")
    if a.media == "movie":
        return f"{base}.{a.year}.{a.quality}.WEB-DL.x264-JDPTEST"
    se = f"S{a.season:02d}" + (f"E{a.episode:02d}" if a.episode is not None else "")
    return f"{base}.{se}.{a.quality}.WEB-DL.x264-JDPTEST"


def cmd_add(a) -> dict:
    rid = a.id or uuid.uuid4().hex[:12]
    name = a.release or release_name(a)
    minutes = a.minutes or (90 if a.media == "movie" else 25)
    work = Path(tempfile.mkdtemp(prefix="jdp-rel-"))
    video = work / f"{name}.mkv"
    if a.pack_episodes:  # season pack: one folder with an episode file each
        if a.media != "tv" or a.episode is not None or a.kind != "nzb":
            raise SystemExit("--pack-episodes needs --media tv, --kind nzb and no --episode")
        video = work / name
        video.mkdir()
        for ep in range(1, a.pack_episodes + 1):
            ep_name = name.replace(f".S{a.season:02d}.", f".S{a.season:02d}E{ep:02d}.")
            make_video(video / f"{ep_name}.mkv", minutes, f"{a.title} S{a.season:02d}E{ep:02d}",
                       max(4, a.size_mb // a.pack_episodes))
    else:
        make_video(video, minutes, f"{a.title} {name.split('.')[-3] if a.media == 'tv' else a.year}", a.size_mb)
    entry = {"id": rid, "title": name, "media": a.media, "kind": a.kind, "visible": not a.hidden,
             "tmdbid": a.tmdbid, "imdbid": a.imdbid, "tvdbid": a.tvdbid, "season": a.season,
             "episode": a.episode, "damage": a.damage, "slow_unpack": a.slow_unpack, "published": time.time()}
    if a.kind == "nzb":
        arch = work / "arch"
        arch.mkdir()
        method = ["-m0=PPMd:mem=64m:o=32", "-mx9"] if a.slow_unpack else ["-mx0"]
        subprocess.run(["7z", "a", *method, f"-v{max(2, a.size_mb // 8)}m", str(arch / f"{name}.7z"), str(video)],
                       check=True, stdout=subprocess.DEVNULL)
        vols = sorted(arch.iterdir())
        subprocess.run(["par2", "create", "-q", "-r10", "-n3", str(arch / f"{name}.par2"), *map(str, vols)],
                       check=True, stdout=subprocess.DEVNULL)
        files = [post_file(p, name) for p in sorted(arch.iterdir())]
        all_segments = [mid for _, segs in files for mid, _ in segs if ".7z." in _subject_of(files, mid)]
        if a.damage == "repair":
            article_path(all_segments[len(all_segments) // 2]).unlink()
        elif a.damage == "fail":
            for mid in all_segments[: int(len(all_segments) * 0.6)]:
                article_path(mid).unlink()
        NZBS.mkdir(parents=True, exist_ok=True)
        write_nzb(NZBS / f"{rid}.nzb", name, files)
        entry["size"] = sum(p.stat().st_size for p in arch.iterdir())
    else:
        seed_dir = SEED / rid
        seed_dir.mkdir(parents=True, exist_ok=True)
        target = seed_dir / video.name
        shutil.move(video, target)
        TORRENTS.mkdir(parents=True, exist_ok=True)
        entry["infohash"] = make_torrent(target, TORRENTS / f"{rid}.torrent")
        entry["size"] = target.stat().st_size
        seeder_add(TORRENTS / f"{rid}.torrent", str(seed_dir))
    shutil.rmtree(work, ignore_errors=True)
    with catalog_lock():
        items = [r for r in load_catalog() if r["id"] != rid]
        items.append(entry)
        save_catalog(items)
    return entry


def _subject_of(files, mid) -> str:
    for subject, segs in files:
        if any(m == mid for m, _ in segs):
            return subject
    return ""


def main() -> None:
    p = argparse.ArgumentParser()
    sub = p.add_subparsers(dest="cmd", required=True)
    add = sub.add_parser("add")
    add.add_argument("--id")
    add.add_argument("--media", choices=("movie", "tv"), required=True)
    add.add_argument("--title", required=True)
    add.add_argument("--year", type=int)
    add.add_argument("--release", help="override the release name")
    add.add_argument("--quality", default="1080p")
    add.add_argument("--tmdbid", type=int)
    add.add_argument("--imdbid")
    add.add_argument("--tvdbid", type=int)
    add.add_argument("--season", type=int)
    add.add_argument("--episode", type=int)
    add.add_argument("--kind", choices=("nzb", "torrent"), required=True)
    add.add_argument("--size-mb", type=int, default=40)
    add.add_argument("--minutes", type=int)
    add.add_argument("--damage", choices=("none", "repair", "fail"), default="none")
    add.add_argument("--hidden", action="store_true", help="not returned by searches until made visible")
    add.add_argument("--pack-episodes", type=int, help="season pack (nzb only) with this many episodes")
    add.add_argument("--slow-unpack", action="store_true",
                     help="PPMd instead of store: unpacking takes several seconds (about 15 MB/s)")
    sub.add_parser("list")
    a = p.parse_args()
    if a.cmd == "add":
        print(json.dumps(cmd_add(a)))
    else:
        print(json.dumps(load_catalog(), indent=2))


if __name__ == "__main__":
    main()
