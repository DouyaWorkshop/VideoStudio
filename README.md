# 超清视频工坊 VideoStudio

低配电脑也能跑的本地视频增强工具：动态模糊 / 4K 超分 / 高帧率插帧 / HDR10 / 音频母带处理。
**100% 本地处理，视频不上传。**

一键把低分辨率、低帧率的视频提升到 4K 144 帧，配合 HDR10 与高码率输出，全部计算都在你自己的电脑上完成。

## 下载

**[点这里下载最新版 →](https://gitee.com/liyuanzhi520/VideoStudio/releases/latest)**

这个链接永远指向最新发行版，不用管版本号是多少。

| 你要什么 | 下哪个文件 |
| --- | --- |
| Windows 装到电脑里用 | `VideoStudio_Setup_x.xx.exe`（双击装） |
| 源码 + ffmpeg + 编译说明 | `VideoStudio_x.xx_source.zip` |
| 苹果 M 系芯片 | `VideoStudio_x.xx_macos-arm64.app.zip` |
| 苹果老 Intel 机器 | `VideoStudio_x.xx_macos-intel.app.zip` |

Linux 版还在补（压缩后仍有 117MB，超过 Gitee 单附件 100MB 上限），做好会放进发行版。

## 功能

- 动态模糊（时间 / 定向），可调强度与角度
- 4K 超分放大，可选锐化
- 高帧率插帧（最高 144 帧），三档质量
- HDR10（bt2020 / PQ，10bit HEVC），参考白 500 nit
- 音频：无损 FLAC 32bit / 192kHz，杜比 5.1 音轨（E-AC-3 / 48kHz / 640kbps，B站可开杜比音效），MP3 顶格 320kbps
- 码率最高 240Mbps（CBR，按 12GB 单文件上限保护）
- 黑白风格 7 档：不处理 / 黑白·普通 / 黑白·淡一点 / 黑白·黑得狠 / 黑白·最浓 / 黑白·老电影 / 老照片·发黄
- 自定义成片文件名（重名自动加序号，不覆盖旧成片）
- 一键重置设置，不乱调就能回到默认
- 自动检查更新（默认走 Gitee Releases，一键下载并安装新版）

## 安装

Windows：下载最新的 `VideoStudio_Setup_x.xx.exe` 双击安装。装到用户目录，不需要管理员权限。
macOS：解压 `.app.zip`，把 VideoStudio.app 拖进「应用程序」，第一次右键 → 打开（绕开未签名拦截）。苹果版要先装一次 ffmpeg：`brew install ffmpeg`。
Linux：下个版本补上。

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

### 更新记录

- v1.88 把源码从头过了一遍：修掉更新源下拉框和实际值错位（看一眼设置再保存就会把 Gitee 改成 GitHub）、同名输出扩展名写死 .mp4、字幕换行写坏配置、下载到限流页会覆盖程序、漏掉的异常静默退出
- v1.87 「声音变清（320k）」立体声加宽加强，双声道不再发闷
- v1.86 音效预设改叫「原声（不加工）」，3D 环绕标注戴耳机，杜比标注本地听会怪
- v1.85 3D 环绕大幅加宽（Haas 8/11ms + 早期反射）；锐度改叫清晰度、规格改叫放大到
- v1.84 黑白风格升级为 7 档（默认拉浓不再发灰），补 gradfun 抗色带；界面选项全部改成大白话
- v1.83 自动更新默认改走 Gitee（GitHub 仓库被停号，检查更新只会 404）；旧配置在启动时自动迁移
- v1.82 新增杜比 5.1 音轨（E-AC-3 / 48kHz / 6 声道 / 640kbps），B站投稿可开杜比音效；处理核心改为不依赖操作系统（macOS / Linux 跨平台版在做）
- v1.81 处理中还能点在线下载/改输出格式、拖新视频进来；两个实例同时启动争抢解包 ffmpeg；自动更新选资产明确优先免安装单文件
- v1.78 新增设置里「恢复默认」，一键把全部参数拉回出厂值
- v1.77 只加水印不开其它滤镜时崩溃；MP3 输出与视频参数打架导致格式转换必失败；超长视频码率上限越界崩任务；倒放整段缓存内存；无音轨转 MP3 给中文提示；取消后残留死进程引用
- v1.53 自动更新替换脚本改用 PowerShell，中文路径不再被 cmd 编码搞坏
- v1.43 在线自动更新
- v1.33 自定义输出文件名 · v1.32 进度三信号 · v1.31 一键黑白灰阶
- v1.30 10bit HDR 源崩溃 · v1.20 HDR10 档锁死编码格式 · v1.10 HDR10 成片偏暗
