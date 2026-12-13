"""Upload the release zip through the sandbox proxy with urllib.

curl + schannel drops large uploads at ~5MB, urllib/OpenSSL is stable.
"""
import json
import os
import ssl
import sys
import time
import urllib.request

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
REL_ID = "480139335"
OWNER, REPO = "adb1145141", "cs2-modded-server"
API = "https://api.github.com"
UP = "https://uploads.github.com"

def _token():
    tok = os.environ.get("GITHUB_TOKEN")
    if tok:
        return tok.strip()
    import subprocess
    p = subprocess.run(["git", "credential", "fill"],
                       input="protocol=https\nhost=github.com\n\n",
                       capture_output=True, text=True, cwd=ROOT)
    for line in p.stdout.splitlines():
        if line.startswith("password="):
            return line.split("=", 1)[1].strip()
    raise SystemExit("no token")


TOKEN = _token()

tag = sys.argv[1]
zpath = os.path.join(ROOT, "modserver_zips", tag + ".zip")
size = os.path.getsize(zpath)

ctx = ssl.create_default_context()
ctx.check_hostname = False
ctx.verify_mode = ssl.CERT_NONE


def api(url, method="GET"):
    req = urllib.request.Request(url, method=method, headers={
        "Authorization": TOKEN, "Accept": "application/vnd.github+json", "User-Agent": "wb"})
    try:
        with urllib.request.urlopen(req, timeout=120, context=ctx) as r:
            return r.status, r.read()
    except urllib.error.HTTPError as e:
        return e.code, e.read()


# remove stale/starter assets with the same name
st, raw = api("%s/repos/%s/%s/releases/%s/assets" % (API, OWNER, REPO, REL_ID))
for a in json.loads(raw or b"[]"):
    if a["name"] == tag + ".zip":
        print("drop stale asset", a["id"], a["state"], flush=True)
        api("%s/repos/%s/%s/releases/assets/%d" % (API, OWNER, REPO, a["id"]), "DELETE")

with open(zpath, "rb") as f:
    blob = f.read()
print("uploading %s (%.1f MB)" % (os.path.basename(zpath), size / 1048576.0), flush=True)
url = "%s/repos/%s/%s/releases/%s/assets?name=%s" % (UP, OWNER, REPO, REL_ID, tag + ".zip")
req = urllib.request.Request(url, data=blob, method="POST", headers={
    "Authorization": TOKEN, "Content-Type": "application/zip",
    "User-Agent": "wb", "Expect": ""})
t0 = time.time()
try:
    with urllib.request.urlopen(req, timeout=1800, context=ctx) as r:
        body = r.read()
        print("upload:", r.status, "in %.0fs" % (time.time() - t0), flush=True)
except urllib.error.HTTPError as e:
    print("upload failed:", e.code, e.read()[:400].decode("utf-8", "ignore"), flush=True)
    sys.exit(1)
except Exception as e:
    print("upload error:", type(e).__name__, str(e)[:200], "after %.0fs" % (time.time() - t0), flush=True)
    sys.exit(1)

d = json.loads(body)
print("asset id", d.get("id"), "state", d.get("state"), "size", d.get("size"), flush=True)
print("download", d.get("browser_download_url"), flush=True)
if d.get("size") != size:
    print("SIZE MISMATCH", flush=True)
    sys.exit(2)
print("OK", flush=True)
