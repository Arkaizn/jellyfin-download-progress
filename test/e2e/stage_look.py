"""Stages a moving download for the look screenshots: alice's Tears of Steel, SABnzbd slowed down.

Usage: python3 -I test/e2e/stage_look.py [speed]   (default 40K; 'off' lifts the limit)
"""
import sys
import time

sys.path.insert(0, "test/stack/lib")
from stack import jellyfin_admin, load_env, radarr, sab, seerr_admin, seerr_login, wait_for  # noqa: E402

TMDB = 133701
speed = sys.argv[1] if len(sys.argv) > 1 else "40K"
if speed == "off":
    sab("config", name="speedlimit", value="")
    sys.exit(0)

env = load_env()
jf, s, r = jellyfin_admin(), seerr_admin(), radarr()
sab("config", name="speedlimit", value=speed)
for m in r.get("/api/v3/movie", params={"tmdbId": TMDB}):
    r.delete(f"/api/v3/movie/{m['id']}", params={"deleteFiles": "true", "addImportExclusion": "false"})
media = (s.get(f"/api/v1/movie/{TMDB}").get("mediaInfo") or {}).get("id")
if media:
    s.delete(f"/api/v1/media/{media}")
# SABnzbd keeps a job (and its finished articles) after Radarr forgets the film: start from zero.
for slot in sab("queue")["queue"]["slots"]:
    if "Tears.of.Steel" in slot["filename"]:
        sab("queue", name="delete", value=slot["nzo_id"], del_files=1)
for slot in sab("history")["history"]["slots"]:
    if "Tears.of.Steel" in slot["name"]:
        sab("history", name="delete", value=slot["nzo_id"], del_files=1)
time.sleep(3)
seerr_login(env["JF_USER1"], env["JF_USER1_PASS"]).post("/api/v1/request", {"mediaType": "movie", "mediaId": TMDB})


def card(step):
    return next((c for c in jf.get("/DownloadProgress/Items")["Items"] if c["Key"] == f"movie:{TMDB}" and c["Step"] == step), None)


wait_for(lambda: card("PendingApproval"), "pending", timeout=30, interval=0.5)
jf.post("/DownloadProgress/Admin/Items/Action", {"Key": f"movie:{TMDB}", "Action": "Approve"})
c = wait_for(lambda: card("Downloading"), "downloading", timeout=120, interval=1)
print("staged:", c["Step"], round(c["Progress"], 3))
