# 超清视频工坊 · 安卓端源码

和 Windows 端功能对齐的安卓版本（v2.07）。纯 Java + 原生 Android 控件，**不用 Gradle**，用 PowerShell 脚本直接调 Android SDK 命令行工具打包。

## 目录结构

```
VideoStudioAndroid/
├─ build_apk.ps1                              打包脚本（一条命令出 APK）
├─ app/src/main/
│  ├─ AndroidManifest.xml                     清单：权限、版本、入口 Activity
│  ├─ java/com/vsstudio/workshop/MainActivity.java   全部界面和处理逻辑（单 Activity）
│  ├─ java/com/arthenica/smartexception/java/Exceptions.java   ffmpeg-kit 用的异常类
│  └─ res/                                    界面样式（drawable / layout / values）
└─ thirdparty/aar_extract/                    第三方 ffmpeg-kit 解包后的文件（仓库里没放，见下）
```

## 编译前要准备的东西（仓库里没放的第三方文件）

1. **Android SDK**（默认路径 `C:\Android\Sdk`），需要：
   - `platforms\android-34\android.jar`
   - `build-tools\34.0.0\`（aapt2、zipalign、apksigner、d8）
   - `build-tools\28.0.3\lib\dx.jar`（脚本用 dx 处理工坊自己的类）
2. **ffmpeg-kit full-gpl 的 AAR**：从 Maven 中央仓下载 `com.arthenica:ffmpeg-kit-full-gpl:6.0-2` 的 `.aar`，解压后把里面的 `classes.jar`、`jni\`、`res\raw\` 等放到 `thirdparty\aar_extract\` 下（校验 `thirdparty\aar_extract\classes.jar` 存在即可）。
   - 这些是第三方二进制（约 77MB），Gitee 仓库放不下也没必要放，自己下一次就行。
3. **JDK**：`javac`、`java`、`keytool` 在 PATH 里。

## 怎么打包

```powershell
pwsh -NoProfile -File .\build_apk.ps1
```

成功后在 `build\VideoStudioAndroid-v2.07.apk`，并复制一份到根目录。首次打包会自动生成调试签名 `debug.keystore`。

## 界面里能调什么

- 输出格式：MP4 / MKV / MOV / WebM / GIF / MP3 / AVI；编码 H.264 / H.265
- 分辨率：原分辨率 / 1080P / 2K / 4K / 8K；帧率：60 / 90 / 120 / 144 / 165 / 185 / 240 / 360 帧和自定义（最高 360）
- 插帧方式 3 档、HDR 观感 4 档、处理范围（含自定义片段 + 预览）、码率 10～240 Mbps
- 旋转 / 镜像 / 裁剪 / 变速 / 倒放；动态模糊（时间、方向）、锐化
- 黑白影调 6 档：普通 / 淡（高级灰）/ 黑得狠 / 最浓 / 老电影 / 老照片发黄
- 字幕（文字 + 5 个位置）、水印（选图 + 位置 + 大小 + 不透明度）
- 音频：原声 / AAC 320k 超分 / 无损 FLAC 96k、192k / 母带精修 / 手动滑块 / 杜比 5.1（E-AC-3 640k）＋ 音效预设
- 设置页：主题色、编码线程、记住参数、退出清理临时文件、关于

## 说明

- 全程本地处理，视频不上传。
- 成片保存在 `Movies/VideoStudioAndroid`。
