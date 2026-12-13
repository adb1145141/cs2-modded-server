"""Package the modding server (no game files) into a folder + zip.

Usage: python package_release.py CS2-modserver-R261213
"""
import os
import shutil
import sys
import time
import zipfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "modserver_zips")

# top-level entries never packaged
EXCLUDE_TOP = {".git", "modserver_zips", "steamcmd", "server"}
EXCLUDE_ANY = {"__pycache__", ".vs", "node_modules"}
EXCLUDE_REL = {
    os.path.join(".workbuddy", "tmp"),
    os.path.join(".workbuddy", "sniper-plugin", "bin"),
    os.path.join(".workbuddy", "sniper-plugin", "obj"),
    os.path.join(".workbuddy", "pause-plugin", "bin"),
    os.path.join(".workbuddy", "pause-plugin", "obj"),
}
EXCLUDE_EXT = {".log", ".zip", ".pyc"}


def should_skip(rel, name):
    parts = rel.replace("\\", "/").split("/")
    if parts[0] in EXCLUDE_TOP:
        return True
    if name in EXCLUDE_ANY:
        return True
    low = rel.replace("\\", "/")
    for e in EXCLUDE_REL:
        if low == e.replace("\\", "/") or low.startswith(e.replace("\\", "/") + "/"):
            return True
    if os.path.splitext(name)[1].lower() in EXCLUDE_EXT:
        return True
    return False


def main():
    if len(sys.argv) < 2:
        print("need package name")
        return 1
    name = sys.argv[1]
    dest = os.path.join(OUT_DIR, name)
    if os.path.exists(dest):
        shutil.rmtree(dest)
    os.makedirs(dest, exist_ok=True)

    copied = 0
    total = 0
    for dirpath, dirnames, filenames in os.walk(ROOT):
        rel_dir = os.path.relpath(dirpath, ROOT)
        if rel_dir == ".":
            rel_dir = ""
        dirnames[:] = [
            d for d in dirnames if not should_skip(os.path.join(rel_dir, d), d)
        ]
        for f in filenames:
            rel = os.path.join(rel_dir, f) if rel_dir else f
            if should_skip(rel, f):
                continue
            src = os.path.join(dirpath, f)
            dst = os.path.join(dest, rel)
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            shutil.copy2(src, dst)
            copied += 1
            total += os.path.getsize(src)
    print("folder %s: %d files, %.1f MB" % (name, copied, total / 1048576.0), flush=True)

    # keep the single install script that the game needs under server/
    vdf = os.path.join(ROOT, "server", "installscript.vdf")
    if os.path.exists(vdf):
        os.makedirs(os.path.join(dest, "server"), exist_ok=True)
        shutil.copy2(vdf, os.path.join(dest, "server", "installscript.vdf"))
        print("kept server/installscript.vdf", flush=True)

    zpath = os.path.join(OUT_DIR, name + ".zip")
    if os.path.exists(zpath):
        os.remove(zpath)
    t0 = time.time()
    with zipfile.ZipFile(zpath, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for dirpath, dirnames, filenames in os.walk(dest):
            for f in filenames:
                full = os.path.join(dirpath, f)
                arc = os.path.join(name, os.path.relpath(full, dest)).replace("\\", "/")
                z.write(full, arc)
    print(
        "zip %s: %.1f MB in %.0fs"
        % (zpath, os.path.getsize(zpath) / 1048576.0, time.time() - t0),
        flush=True,
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
