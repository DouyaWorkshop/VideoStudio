# -*- coding: utf-8 -*-
"""把跨平台（Linux / macOS）成品按老规则打包：Linux 单文件 tar.gz，macOS .app.zip。"""
import os, sys, zipfile, tarfile, io, shutil

ROOT = r"C:\Users\Administrator\Doubao\chats\2026-12-24\new-chat\VideoStudio\cross"
OUT = os.path.join(ROOT, "out")
DESK = r"C:\Users\Administrator\Desktop\超清视频工坊_跨平台版"
VER = "2.07"

os.makedirs(DESK, exist_ok=True)

# ---------- Linux ----------
launcher = os.path.join(OUT, "single-linux-x64", "VideoStudio")
txt = os.path.join(ROOT, "使用说明.txt")
with open(txt, encoding="utf-8") as f:
    usage = f.read()

tar_path = os.path.join(DESK, f"VideoStudio_{VER}_linux-x64.tar.gz")
with tarfile.open(tar_path, "w:gz") as tf:
    for name, path, mode in [("VideoStudio", launcher, 0o755), ("使用说明.txt", txt, 0o644)]:
        with open(path, "rb") as fh:
            data = fh.read()
        info = tarfile.TarInfo(name)
        info.size = len(data)
        info.mode = mode
        info.uid = 0
        info.gid = 0
        info.uname = ""
        info.gname = ""
        info.mtime = 0
        tf.addfile(info, io.BytesIO(data))
print("linux ->", tar_path, os.path.getsize(tar_path))

# ---------- macOS ----------
plist_tpl = """<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>超清视频工坊</string>
  <key>CFBundleDisplayName</key><string>超清视频工坊</string>
  <key>CFBundleIdentifier</key><string>com.douyalab.videostudio</string>
  <key>CFBundleVersion</key><string>{ver}</string>
  <key>CFBundleShortVersionString</key><string>{ver}</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleExecutable</key><string>VideoStudio</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
""".format(ver=VER)

for rid, tag in [("osx-arm64", "macos-arm64"), ("osx-x64", "macos-intel")]:
    exe = os.path.join(OUT, f"single-{rid}", "VideoStudio")
    zip_path = os.path.join(DESK, f"VideoStudio_{VER}_{tag}.app.zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        ei = zipfile.ZipInfo("VideoStudio.app/Contents/MacOS/VideoStudio")
        ei.external_attr = (0o100755 << 16)  # 可执行位
        ei.compress_type = zipfile.ZIP_DEFLATED
        with open(exe, "rb") as fh:
            z.writestr(ei, fh.read())
        pi = zipfile.ZipInfo("VideoStudio.app/Contents/Info.plist")
        pi.external_attr = (0o100644 << 16)
        pi.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(pi, plist_tpl.encode("utf-8"))
    print(tag, "->", zip_path, os.path.getsize(zip_path))
