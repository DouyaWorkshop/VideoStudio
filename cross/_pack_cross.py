# -*- coding: utf-8 -*-
"""把跨平台（Linux / macOS）成品按老规则打包：Linux 单文件 tar.gz，macOS .app.zip。
版本号自动从 VideoStudioCross.csproj 读取，不再写死；输出目录默认桌面，可用第 1 个参数覆盖。
"""
import os, re, sys, zipfile, tarfile, io

ROOT = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(ROOT, "out")
DESK = os.path.expanduser("~/Desktop/超清视频工坊_跨平台版")
if len(sys.argv) > 1:
    DESK = os.path.abspath(sys.argv[1])
os.makedirs(DESK, exist_ok=True)

csproj = os.path.join(ROOT, "VideoStudioCross.csproj")
with open(csproj, encoding="utf-8-sig") as f:
    m = re.search(r"<Version>\s*([^<]+?)\s*</Version>", f.read())
if not m:
    raise SystemExit("VideoStudioCross.csproj 里找不到 <Version>")
VER = m.group(1)

usage_src = os.path.join(ROOT, "使用说明.txt")
with open(usage_src, "r", encoding="utf-8") as f:
    usage_text = f.read().replace("2.08", VER)


def check_file(path, desc):
    if not os.path.isfile(path):
        raise SystemExit("缺少文件：%s（%s）" % (path, desc))
    return path


# ---------- Linux ----------
for rid, tag in [("linux-x64", "linux-x64")]:
    launcher = check_file(os.path.join(OUT, "single-" + rid, "VideoStudio"), "先构建 " + rid)
    tar_path = os.path.join(DESK, f"VideoStudio_{VER}_{tag}.tar.gz")
    with tarfile.open(tar_path, "w:gz") as tf:
        with open(launcher, "rb") as fh:
            data = fh.read()
        info = tarfile.TarInfo("VideoStudio")
        info.size = len(data)
        info.mode = 0o755
        info.uid = info.gid = 0
        info.uname = info.gname = ""
        info.mtime = 0
        tf.addfile(info, io.BytesIO(data))
        extra = usage_text.encode("utf-8")
        info2 = tarfile.TarInfo("使用说明.txt")
        info2.size = len(extra)
        info2.mode = 0o644
        info2.uid = info2.gid = 0
        info2.uname = info2.gname = ""
        info2.mtime = 0
        tf.addfile(info2, io.BytesIO(extra))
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
    exe = check_file(os.path.join(OUT, "single-" + rid, "VideoStudio"), "先构建 " + rid)
    zip_path = os.path.join(DESK, f"VideoStudio_{VER}_{tag}.app.zip")
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
        ei = zipfile.ZipInfo("VideoStudio.app/Contents/MacOS/VideoStudio")
        ei.external_attr = (0o100755 << 16)
        ei.compress_type = zipfile.ZIP_DEFLATED
        with open(exe, "rb") as fh:
            z.writestr(ei, fh.read())
        pi = zipfile.ZipInfo("VideoStudio.app/Contents/Info.plist")
        pi.external_attr = (0o100644 << 16)
        pi.compress_type = zipfile.ZIP_DEFLATED
        z.writestr(pi, plist_tpl.encode("utf-8"))
        z.writestr(zipfile.ZipInfo("VideoStudio.app/Contents/PkgInfo"), b"APPL????")
    print(tag, "->", zip_path, os.path.getsize(zip_path))
