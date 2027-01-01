# 超清视频工坊 · 跨平台版源码（Linux / macOS / Windows）

浏览器界面的跨平台版本，和 Windows 桌面端共用同一套处理核心（`..\src\Ffmpeg.cs`）。
程序启动后在本地起一个网页服务（只监听本机），自动用默认浏览器打开界面，参数、滤镜、编码全部复用 Windows 端的逻辑。

## 目录结构

```
cross/
├─ VideoStudioCross.csproj   工程文件（.NET 8，目标 win-x64 / linux-x64 / osx-x64 / osx-arm64）
├─ Program.cs                入口：--cli 跑命令行，不带参数起服务并开浏览器
├─ WebServer.cs              本地网页服务 + 调 FfmpegService 执行任务、回报进度
├─ ui.html                   界面（所有选项都在这里）
├─ _pack_cross.py            打包脚本：Linux 出 tar.gz，macOS 出 .app.zip
├─ 使用说明.txt              给用户看的说明（会一起打进包里）
└─ tools/                    要内嵌的第三方程序（仓库里没放，见下）
```

## 编译

需要 .NET 8 SDK。在 `cross` 目录下：

```powershell
dotnet publish -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out\single-linux-x64
dotnet publish -c Release -r osx-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out\single-osx-arm64
dotnet publish -c Release -r osx-x64   --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o out\single-osx-x64
```

然后 `python _pack_cross.py` 打包（脚本里的输出目录按自己电脑改）。

## tools 目录里要放的第三方文件（仓库没放，因为单个太大）

工程会按目标平台把对应的 ffmpeg / yt-dlp 当资源内嵌进单文件，运行时解包到 `~/.local/share/VideoStudio/bin`。放齐下面 5 个文件即可，文件名要一字不差：

| 放到 tools\ 下的文件名 | 用途 | 从哪来 |
|---|---|---|
| `ffmpeg-linux-x64` | Linux 版 ffmpeg（静态构建，约 182MB） | BtbN/FFmpeg-Builds 的 linux64 gpl 包（本仓库发布用的是 `N-131207-gda8c815cd5-20261230`），解出 `ffmpeg` 改名 |
| `yt-dlp-linux` | Linux 版在线视频解析（约 41MB） | https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_linux |
| `ffmpeg-macos-x64` | Intel Mac 版 ffmpeg（约 79MB） | https://github.com/eugeneware/ffmpeg-static/releases/download/b6.0/ffmpeg-darwin-x64.gz 解压改名 |
| `ffmpeg-macos-arm64` | Apple 芯片 Mac 版 ffmpeg（约 46MB） | https://github.com/eugeneware/ffmpeg-static/releases/download/b6.0/ffmpeg-darwin-arm64.gz 解压改名 |
| `yt-dlp-macos` | macOS 版在线视频解析（约 38MB） | https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp_macos |

缺了某个文件时，工程只会跳过对应的 `EmbeddedResource`（条件 `Exists(...)`），编出来的包就没有内置引擎。

## 说明

- 界面在 `ui.html`，改界面只改这一个文件。
- 处理逻辑不在这个目录，在 `..\src\Ffmpeg.cs`（和 Windows 桌面版同一份）。
- 全程本地处理，视频不上传。
