"""Create a GitHub release and upload the packaged zip.

Usage: python publish_release.py CS2-modserver-R261213 "<release body file>"
Env: GITHUB_TOKEN optional; falls back to `git credential fill`.
"""
import json
import mimetypes
import os
import ssl
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request

OWNER = "adb1145141"
REPO = "cs2-modded-server"
API = "https://api.github.com"
UPLOAD = "https://uploads.github.com"
ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))


def get_token():
    tok = os.environ.get("GITHUB_TOKEN")
    if tok:
        return tok.strip()
    p = subprocess.run(
        ["git", "credential", "fill"],
        input="protocol=https\nhost=github.com\n\n",
        capture_output=True,
        text=True,
        cwd=ROOT,
    )
    for line in p.stdout.splitlines():
        if line.startswith("password="):
            return line.split("=", 1)[1].strip()
    raise SystemExit("no token: " + p.stderr.strip())


def opener(use_proxy):
    ctx = ssl.create_default_context()
    ctx.check_hostname = False
    ctx.verify_mode = ssl.CERT_NONE
    handlers = [urllib.request.HTTPSHandler(context=ctx)]
    if not use_proxy:
        handlers.append(urllib.request.ProxyHandler({}))
    return urllib.request.build_opener(*handlers)


def call(op, method, url, data=None, headers=None, ctype="application/json"):
    h = {"Authorization": "Bearer " + TOKEN, "Accept": "application/vnd.github+json",
         "X-GitHub-Api-Version": "2022-11-28", "User-Agent": "workbuddy-release"}
    if headers:
        h.update(headers)
    body = data
    if body is not None and ctype == "application/json" and not isinstance(body, bytes):
        body = json.dumps(body).encode()
    req = urllib.request.Request(url, data=body, method=method, headers=h)
    if body is not None:
        req.add_header("Content-Type", ctype)
    if body is not None:
        req.add_header("Content-Length", str(len(body)))
    try:
        with op.open(req, timeout=600) as r:
            raw = r.read()
            return r.status, raw
    except urllib.error.HTTPError as e:
        return e.code, e.read()


def main():
    global TOKEN
    tag = sys.argv[1]
    body_path = sys.argv[2] if len(sys.argv) > 2 else None
    zpath = os.path.join(ROOT, "modserver_zips", tag + ".zip")
    body = ""
    if body_path and os.path.exists(body_path):
        body = open(body_path, encoding="utf-8").read()

    TOKEN = get_token()
    use_proxy = "--no-proxy" not in sys.argv
    op = opener(use_proxy)
    print("proxy:", "env" if use_proxy else "direct", flush=True)

    st, raw = call(op, "GET", API + "/user")
    print("auth check:", st, raw[:120].decode("utf-8", "ignore"), flush=True)
    if st != 200:
        return 1

    # existing release?
    st, raw = call(op, "GET", "%s/repos/%s/%s/releases/tags/%s" % (API, OWNER, REPO, tag))
    if st == 200:
        rel = json.loads(raw)
        print("release exists id=", rel["id"], flush=True)
    else:
        payload = {
            "tag_name": tag,
            "target_commitish": "main",
            "name": tag,
            "body": body,
            "draft": False,
            "prerelease": False,
        }
        st, raw = call(op, "POST", "%s/repos/%s/%s/releases" % (API, OWNER, REPO), payload)
        print("create release:", st, raw[:300].decode("utf-8", "ignore"), flush=True)
        if st not in (200, 201):
            return 1
        rel = json.loads(raw)
    rid = rel["id"]
    print("release url:", rel["html_url"], flush=True)

    if not os.path.exists(zpath):
        print("no zip found at", zpath, "-> release without asset", flush=True)
        return 0
    size = os.path.getsize(zpath)
    name = os.path.basename(zpath)
    print("uploading %s (%.1f MB)" % (name, size / 1048576.0), flush=True)
    with open(zpath, "rb") as f:
        blob = f.read()
    url = "%s/repos/%s/%s/releases/%s/assets?name=%s" % (
        UPLOAD, OWNER, REPO, rid, urllib.parse.quote(name))
    st, raw = call(op, "POST", url, blob, headers={"Content-Type": "application/zip"},
                   ctype="application/octet-stream")
    print("upload:", st, raw[:400].decode("utf-8", "ignore"), flush=True)
    return 0 if st in (200, 201) else 1


if __name__ == "__main__":
    sys.exit(main())
