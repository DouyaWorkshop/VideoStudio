# 超清视频工坊 VideoStudio

低配电脑也能跑的本地视频增强工具：动态模糊 / 4K 超分 / 高帧率插帧 / HDR10 / 音频母带处理。
**100% 本地处理，视频不上传。**

一键把低分辨率、低帧率的视频提升到 4K 144 帧，配合 HDR10 与高码率输出，全部计算都在你自己的电脑上完成。

## 下载

**网盘下载（推荐，国内直连不用翻墙）**
蓝奏云：https://78916767.lanzout.com/b01i67vcqd 　提取码：**4K**

进去按名字挑，别下错：

| 文件 | 大小 | 给谁用 |
| --- | --- | --- |
| 超清视频工坊.exe | 291MB | Windows 免安装版，双击就用（推荐） |
| 超清视频工坊_安装包_v1.82.exe | 99MB | Windows 安装包，装完桌面出图标 |
| VideoStudio_1.82_macos-arm64.app.zip | 27MB | 苹果 M1 / M2 / M3 / M4 |
| VideoStudio_1.82_macos-intel.app.zip | 29MB | 苹果老 Intel 机器 |
| VideoStudio_1.82_linux-x64.tar.xz | 117MB | Linux 64 位 |

**这个仓库只放源码。** 程序文件太大（单个 291MB），Gitee 单文件上限 100MB 传不上来，所以成品都放网盘，源码放这里给大家看和学习。

## 功能

- 动态模糊（时间 / 定向），可调强度与角度
- 4K 超分放大，可选锐化
- 高帧率插帧（最高 144 帧），三档质量
- HDR10（bt2020 / PQ，10bit HEVC），参考白 500 nit
- 音频：无损 FLAC 32bit / 192kHz，杜比 5.1 音轨（E-AC-3 / 48kHz / 640kbps，B站可开杜比音效），MP3 顶格 320kbps
- 码率最高 240Mbps（CBR，按 12GB 单文件上限保护）
- 黑白灰阶、字幕、水印、剪辑、格式转换（MP4/MKV/WebM/AVI/GIF/MP3）
- 一键重置设置，不乱调就能回到默认
- 自动检查更新（走 GitHub Releases，含 sha256 校验；网盘版可手动换新）

## 安装

Windows：网盘下载「超清视频工坊.exe」双击即用，或者下安装包装进电脑。
macOS：解压 `.app.zip`，把 VideoStudio.app 拖进「应用程序」，第一次右键 → 打开（绕开未签名拦截）。苹果版要先装一次 ffmpeg：`brew install ffmpeg`。
Linux：`tar -xJf VideoStudio_1.82_linux-x64.tar.xz` → `chmod +x VideoStudio` → `./VideoStudio`（引擎已内置）。

## 跨平台版说明

macOS / Linux 版没有原生窗口，程序启动后会用浏览器打开一个本机页面（127.0.0.1）当界面，功能互相对齐。
命令行也能用：`./VideoStudio --cli --input 片子.mp4 --out 输出目录 --scale 4k --fps 144 --audio dolby`

## 自己编译

1. 装 .NET 8 SDK
2. 把 `ffmpeg.exe`、`yt-dlp.exe` 放进 `src\tools\`（这两个太大没放进仓库，可从网盘的源码包里拿）
3. 在 `src` 目录执行：

```
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o ..\publish
```

## 环境

Windows 10/11，x64。有 Intel 核显可开启 QSV 硬件加速，没有也能纯 CPU 跑。

## 授权

作者保留所有权利（暂未选择开源许可证）。

## 版本

两位小数版本号：修一个小 bug +0.01，修一个大 bug +0.10，加一个小功能 +0.01，加一个大功能 +0.10。
当前 v1.82。

### 更新记录

- v1.82 新增杜比 5.1 音轨（E-AC-3 / 48kHz / 6 声道 / 640kbps），B站投稿可开杜比音效；处理核心改为不依赖操作系统（macOS / Linux 跨平台版在做）
- v1.81 处理中还能点在线下载/改输出格式、拖新视频进来（界面状态会跟跑着的任务对不上）；两个实例同时启动争抢解包 ffmpeg；自动更新选资产明确优先免安装单文件
- v1.78 新增设置里「恢复默认」，一键把全部参数拉回出厂值
- v1.77 只加水印不开其它滤镜时崩溃；MP3 输出与视频参数打架导致格式转换必失败（音频顶格 320kbps）；超长视频码率上限 Math.Clamp 越界崩任务；倒放整段缓存内存导致 4K 长片爆内存（改为预估超 2GB 明确拒绝）；无音轨转 MP3 给中文提示；取消后残留死进程引用
- v1.53 自动更新替换脚本改用 PowerShell，中文路径不再被 cmd 编码搞坏
- v1.43 在线自动更新
- v1.33 自定义输出文件名 · v1.32 进度三信号 · v1.31 一键黑白灰阶
- v1.30 10bit HDR 源崩溃 · v1.20 HDR10 档锁死编码格式 · v1.10 HDR10 成片偏暗
