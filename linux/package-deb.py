#!/usr/bin/env python3
"""Build dist/Dumpcito-Linux.deb from a `dotnet publish` output. Python 3 standard library only.

Usage: python3 -I linux/package-deb.py [--publish-dir DIR] [--out FILE] [--version X.Y.Z]
Default publish dir: linux/Dumpcito.Linux/bin/Release/net8.0/linux-x64/publish
"""
import argparse
import gzip
import hashlib
import io
import os
import sys
import tarfile
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)

DESKTOP = """[Desktop Entry]
Type=Application
Name=Dumpcito
Comment=Desk assistant: what needs you, meeting prep, ask Claude
Exec=/opt/dumpcito/Dumpcito
Icon=dumpcito
Terminal=false
Categories=Utility;Office;
StartupNotify=false
"""

AUTOSTART = DESKTOP.replace("Exec=/opt/dumpcito/Dumpcito", "Exec=/opt/dumpcito/Dumpcito --autostart") + "X-GNOME-Autostart-enabled=true\n"


def tar_gz(entries, mtime):
    """entries: list of (path, kind, mode, data). kind 'd' (dir) or 'f' (file). root:root, fixed mtime."""
    raw = io.BytesIO()
    with tarfile.open(fileobj=raw, mode="w", format=tarfile.GNU_FORMAT) as tf:
        for path, kind, mode, data in entries:
            ti = tarfile.TarInfo(path)
            ti.uid = ti.gid = 0
            ti.uname = ti.gname = "root"
            ti.mtime = mtime
            ti.mode = mode
            if kind == "d":
                ti.type = tarfile.DIRTYPE
                tf.addfile(ti)
            else:
                ti.size = len(data)
                tf.addfile(ti, io.BytesIO(data))
    out = io.BytesIO()
    with gzip.GzipFile(fileobj=out, mode="wb", mtime=0, compresslevel=9) as gz:
        gz.write(raw.getvalue())
    return out.getvalue()


def ar_archive(members, mtime):
    """GNU/common ar: members is a list of (name, bytes)."""
    out = bytearray(b"!<arch>\n")
    for name, data in members:
        header = ("%-16s%-12d%-6d%-6d%-8s%-10d`\n" % (name + "/", mtime, 0, 0, "100644", len(data))).encode("ascii")
        assert len(header) == 60, header
        out += header + data
        if len(data) % 2:
            out += b"\n"
    return bytes(out)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--publish-dir", default=os.path.join(HERE, "Dumpcito.Linux", "bin", "Release", "net8.0", "linux-x64", "publish"))
    ap.add_argument("--out", default=os.path.join(ROOT, "dist", "Dumpcito-Linux.deb"))
    ap.add_argument("--version", default="0.2.0")
    ap.add_argument("--icon", default=os.path.join(HERE, "Dumpcito.Linux", "Assets", "dumpcito.png"))
    a = ap.parse_args()

    exe_path = os.path.join(a.publish_dir, "Dumpcito")
    if not os.path.isfile(exe_path):
        sys.exit("publish output not found: " + exe_path)
    with open(exe_path, "rb") as f:
        exe = f.read()
    with open(a.icon, "rb") as f:
        icon = f.read()

    mtime = int(os.environ.get("SOURCE_DATE_EPOCH", time.time()))

    files = [
        ("opt/dumpcito/Dumpcito", 0o755, exe),
        ("usr/share/applications/dumpcito.desktop", 0o644, DESKTOP.encode()),
        ("etc/xdg/autostart/dumpcito.desktop", 0o644, AUTOSTART.encode()),
        ("usr/share/icons/hicolor/256x256/apps/dumpcito.png", 0o644, icon),
    ]

    dirs = set()
    for path, _, _ in files:
        parts = path.split("/")[:-1]
        for i in range(1, len(parts) + 1):
            dirs.add("/".join(parts[:i]))
    data_entries = [("./", "d", 0o755, None)]
    data_entries += [("./" + d + "/", "d", 0o755, None) for d in sorted(dirs)]
    data_entries += [("./" + p, "f", m, d) for p, m, d in files]
    data_tgz = tar_gz(data_entries, mtime)

    installed_kb = (sum(len(d) for _, _, d in files) + 1023) // 1024
    control = (
        "Package: dumpcito\n"
        "Version: %s\n"
        "Architecture: amd64\n"
        "Maintainer: Dumpcito\n"
        "Section: utils\n"
        "Priority: optional\n"
        "Installed-Size: %d\n"
        "Depends: libc6, libfontconfig1, libx11-6, libice6, libsm6, libxext6, libxcursor1, libxrandr2, libxi6\n"
        "Recommends: libnotify-bin\n"
        "Description: Desk assistant that tells you what needs you\n"
        " Dumpcito watches Slack, email, your calendar and Salesforce through your\n"
        " own Claude login, tells you what needs you, prepares you for meetings and\n"
        " answers questions. Read-only: it never sends or changes anything.\n"
        " Needs the Claude Code command-line tool, which the setup installs.\n"
    ) % (a.version, installed_kb)
    md5s = "".join("%s  %s\n" % (hashlib.md5(d).hexdigest(), p) for p, _, d in files)
    control_tgz = tar_gz([
        ("./", "d", 0o755, None),
        ("./control", "f", 0o644, control.encode()),
        ("./md5sums", "f", 0o644, md5s.encode()),
    ], mtime)

    deb = ar_archive([
        ("debian-binary", b"2.0\n"),
        ("control.tar.gz", control_tgz),
        ("data.tar.gz", data_tgz),
    ], mtime)
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    with open(a.out, "wb") as f:
        f.write(deb)
    print("wrote %s (%d bytes)" % (a.out, len(deb)))


if __name__ == "__main__":
    main()
