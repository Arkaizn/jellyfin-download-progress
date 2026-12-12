"""The Radarr/Sonarr and download client buttons on the TEST stack: sets the link addresses to the host ports the
headless browser reaches, runs test/e2e/browser/arr_links.mjs, then clears them again.

Usage: python3 -I test/e2e/arr_links.py
"""
from __future__ import annotations

import subprocess
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "stack" / "lib"))
from stack import RADARR, SABNZBD, SONARR, jellyfin_admin  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]


def main() -> int:
    jf = jellyfin_admin()
    jf.post("/DownloadProgress/Admin/Settings", {"RadarrLinkUrl": RADARR, "SonarrLinkUrl": SONARR, "SabnzbdLinkUrl": SABNZBD})
    try:
        return subprocess.run(["scripts/browser.sh", "arr_links.mjs"], cwd=ROOT, check=False).returncode
    finally:
        jf.post("/DownloadProgress/Admin/Settings", {"RadarrLinkUrl": "", "SonarrLinkUrl": "", "SabnzbdLinkUrl": ""})


if __name__ == "__main__":
    sys.exit(main())
