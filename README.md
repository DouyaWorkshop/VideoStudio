# 超清视频工坊 VideoStudio

低配电脑也能跑的本地视频增强工具：动态模糊 / 8K 超分 / 高帧率插帧 / HDR10 / 音频母带处理。
**100% 本地处理，视频不上传。**

支持 **Windows 电脑、安卓手机、Linux 电脑、苹果电脑（macOS）**。把低分辨率、低帧率的视频提升到 8K、最高 360 帧，配合 HDR10 与高码率输出，全部计算都在你自己的设备上完成。

## 下载哪个文件（看设备下）

打开右边的 **Releases** → 点最新那个版本（现在是 **v2.08**），里面按你的设备下对应的那一个：

| 你的设备 | 下载这个文件 | 大小 | 怎么用 |
|---|---|---|---|
| Windows 10/11 电脑 | `VideoStudio_Setup_2.08.exe` | 96.5MB | 双击安装，桌面出图标 |
| 安卓手机 / 平板 | `VideoStudio_Android_2.08.apk` | 77.0MB | 传到手机点开安装（要允许“安装未知来源应用”） |
| Linux 电脑（x64） | `VideoStudio_2.08_linux-x64.tar.gz` | 96.8MB | 单个完整包，解压后运行（已内置 ffmpeg，精简版不带在线下载） |
| 苹果电脑 M1 / M2 / M3 / M4 | `VideoStudio_2.08_macos-arm64.app.zip` | 80.6MB | 解压出 VideoStudio.app，拖进“应用程序”，第一次右键 → 打开 |
| 苹果电脑 Intel 芯片 | `VideoStudio_2.08_macos-intel.app.zip` | 87.5MB | 同上 |
| 苹果手机 iPhone | 暂时没有 | — | 还没做，先别找 |

几个容易踩的坑：

- 文件名里的版本号会跟着新版变（以后可能是 2.09、2.10），认准最新那个 Release 就行。
- Windows 的 `.exe` 只给 Windows 用；安卓的 `.apk` 只给手机用，别混着装。
- Linux 现在是单个完整包（96.8MB，不到 100MB，不用合并分卷），在终端里：
  ```
  tar -xzf VideoStudio_2.08_linux-x64.tar.gz
  chmod +x VideoStudio
  ./VideoStudio
  ```
- Linux 和 macOS 版都已经把 ffmpeg 打进包里了，不用另装（Linux 精简版没带 yt-dlp，所以小了一圈）；macOS 第一次处理时会把内置 ffmpeg 解到 `~/.local/share/VideoStudio/bin`，多等几秒。
- Linux / macOS 版是浏览器界面（运行后自动开浏览器），Windows 版是原生窗口界面。

网盘备用（蓝奏云，密码 4K）：https://78916767.lanzout.com/b01i67vcqd

## 功能

- 动态模糊（时间 / 定向），可调强度与角度
- 8K 超分放大，可选锐化
- 高帧率插帧：最高 360 帧，也可以自己填帧率
- HDR10（bt2020 / PQ，10bit HEVC），参考白 500 nit
- 音频：无损 FLAC 32bit / 192kHz，杜比 5.1 音轨（E-AC-3 / 48kHz / 640kbps，B站可开杜比音效），MP3 顶格 320kbps
- 码率最高 240Mbps（CBR，按 12GB 单文件上限保护）
- 黑白灰阶 6 档、字幕、水印、剪辑、格式转换（MP4/MKV/MOV/WebM/AVI/GIF/MP3）
- 一键重置设置，不乱调就能回到默认
- 自动更新：Gitee 连不上自动转 GitHub，两个都连不上会引导去蓝奏云手动下

## 安装

从 [Releases](../../releases) 下对应设备的文件，按上表的用法来。安卓版装完就能用；Windows 版双击安装包安装；Linux / macOS 解压即用。

## 环境

- Windows：Windows 10/11，x64。有 Intel 核显可开 QSV 硬件加速，没有也能 CPU 跑。
- 安卓：Android 8.0 及以上。
- Linux：x64 发行版，自带 ffmpeg（精简版不带 yt-dlp 在线下载）。
- macOS：macOS 11 及以上，分 Apple 芯片和 Intel 两个包，包内自带 ffmpeg 和 yt-dlp。

## 源码目录

- `src/` —— Windows 桌面版源码（C# WinForms）
- `VideoStudioAndroid/` —— 安卓版源码（Java，无 Gradle，用 `build_apk.ps1` 打包）
- `cross/` —— Linux / macOS 跨平台版源码（.NET 8，本地网页界面，复用 `src/Ffmpeg.cs`）

每个目录里的 README 写了怎么编译。ffmpeg、yt-dlp、ffmpeg-kit 这些第三方大文件不在仓库里，README 里给了获取方式和放置路径。

## 授权

作者保留所有权利（暂未选择开源许可证）。

## 版本

两位小数版本号：修一个小 bug +0.01，修一个大 bug +0.10，加一个小功能 +0.01，加一个大功能 +0.10。
当前 v2.08。

### 更新记录

- v2.08 修复：GitHub 备用更新地址还指向被封旧号；关掉「记住上次参数」没生效；恢复设置时 8K 把编码格式冲成 H.265；MP3 输出碰无损/母带音频因采样率过高报错；预览框字体泄漏；跨平台版变速 100% 变 0.5 倍、日志重复刷屏；安卓关掉「记住参数」没生效、启动恢复参数会弹输入框；Linux 版去掉用不上的在线下载组件，包从 135.9MB 降到 96.8MB
- v2.07 更新加了备用接力：Gitee 连不上或报错时自动转 GitHub 下载；两个自动源都连不上时打开蓝奏云文件夹手动下载（密码 4K）
- v2.06 超显示器帧率的确认框加「我知道了，不再提醒」勾选；界面本机说法改成通用表述，方便开源
- v1.82 新增杜比 5.1 音轨（E-AC-3 / 48kHz / 6 声道 / 640kbps），B站投稿可开杜比音效；处理核心改为不依赖操作系统（macOS / Linux 跨平台版在做）
- v1.81 处理中还能点在线下载/改输出格式、拖新视频进来（界面状态会跟跑着的任务对不上）；两个实例同时启动争抢解包 ffmpeg；自动更新选资产明确优先免安装单文件
- v1.78 新增设置里「恢复默认」，一键把全部参数拉回出厂值
- v1.77 只加水印不开其它滤镜时崩溃；MP3 输出与视频参数打架导致格式转换必失败（音频顶格 320kbps）；超长视频码率上限 Math.Clamp 越界崩任务；倒放整段缓存内存导致 4K 长片爆内存（改为预估超 2GB 明确拒绝）；无音轨转 MP3 给中文提示；取消后残留死进程引用
- v1.53 自动更新替换脚本改用 PowerShell，中文路径不再被 cmd 编码搞坏
- v1.43 在线自动更新
- v1.33 自定义输出文件名 · v1.32 进度三信号 · v1.31 一键黑白灰阶
- v1.30 10bit HDR 源崩溃 · v1.20 HDR10 档锁死编码格式 · v1.10 HDR10 成片偏暗
