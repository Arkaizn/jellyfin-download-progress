#!/usr/bin/env python3
"""Add or replace one version in manifest.json, the Jellyfin plugin repository file.

Usage: scripts/manifest.py VERSION ZIP
The zip must be uploaded unchanged to the GitHub release tagged vVERSION, because Jellyfin
checks its MD5 checksum against the one written here.
"""
import hashlib
import json
import re
import sys
from datetime import datetime, timezone
from pathlib import Path

REPO = "https://github.com/Arkaizn/jellyfin-download-progress"
ROOT = Path(__file__).resolve().parent.parent

version, zip_path = sys.argv[1], Path(sys.argv[2])
build = (ROOT / "build.yaml").read_text()


def field(name: str) -> str:
    """Read a one-line or folded (>) value from build.yaml."""
    m = re.search(rf'^{name}: *(>\n((?:  .*\n?)+)|"(.*)")', build, re.M)
    if not m:
        raise SystemExit(f"build.yaml has no {name}")
    return m.group(3) if m.group(3) is not None else " ".join(l.strip() for l in m.group(2).splitlines()).strip()


entry = {
    "version": version,
    "changelog": field("changelog"),
    "targetAbi": field("targetAbi"),
    "sourceUrl": f"{REPO}/releases/download/v{version}/{zip_path.name}",
    "checksum": hashlib.md5(zip_path.read_bytes()).hexdigest(),
    "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
}

path = ROOT / "manifest.json"
manifest = json.loads(path.read_text()) if path.exists() else [{}]
plugin = manifest[0]
plugin.update({
    "guid": field("guid"),
    "name": field("name"),
    "description": field("description"),
    "overview": field("overview"),
    "owner": field("owner"),
    "category": field("category"),
})
versions = [v for v in plugin.get("versions", []) if v["version"] != version]
plugin["versions"] = sorted([entry, *versions], key=lambda v: [int(x) for x in v["version"].split(".")], reverse=True)
path.write_text(json.dumps(manifest, indent=2) + "\n")
print(f"manifest.json: {plugin['name']} {version}, checksum {entry['checksum']}")
