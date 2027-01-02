using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoStudio;

public sealed class VideoInfo
{
    public string Path { get; set; }
    public string FileName { get; set; }
    public long SizeBytes { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double Fps { get; set; }
    public double Duration { get; set; }
    public string Codec { get; set; }
    public bool HasAudio { get; set; }
    public string AudioCodec { get; set; }
    public bool IsHdr { get; set; }
    public string HdrTransfer { get; set; }

    public string ResolutionText => $"{Width}×{Height}";
    public string FpsText => Math.Abs(Fps - Math.Round(Fps)) < 0.02 ? $"{Math.Round(Fps):0} fps" : $"{Fps:0.##} fps";
    // 原来直接用 WinForms 的 Theme.FormatTime，跨平台版没有 Theme，就把同一套格式化逻辑放这里
    public string DurationText
    {
        get
        {
            double seconds = Duration;
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
            int total = (int)Math.Round(seconds);
            int h = total / 3600, m = (total % 3600) / 60, s = total % 60;
            return h > 0 ? $"{h:00}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
        }
    }
    public string SizeText
    {
        get
        {
            double mb = SizeBytes / 1024.0 / 1024.0;
            return mb >= 1024 ? $"{mb / 1024.0:0.##} GB" : $"{mb:0.##} MB";
        }
    }
}

public enum BlurMode { Off, Temporal, Directional }
public enum FpsQuality { Standard, High, Blend }
public enum EncodeCodec { H264, HEVC }
public enum AccelMode { Auto, Cpu, Qsv, Nvenc, Amf }
public enum OutFormat { Mp4, Mkv, Mov, Webm, Gif, Mp3, Avi }

public static class OutFormatExt
{
    public static string Ext(OutFormat f) => f switch
    {
        OutFormat.Mkv => "mkv",
        OutFormat.Mov => "mov",
        OutFormat.Webm => "webm",
        OutFormat.Gif => "gif",
        OutFormat.Mp3 => "mp3",
        OutFormat.Avi => "avi",
        _ => "mp4"
    };
}

public sealed class OnlineVideoInfo
{
    public string Title { get; set; }
    public double Duration { get; set; }
    public int MaxHeight { get; set; }
    public string Url { get; set; }
}
public enum QualityPreset { High, Balanced, Ultra }
public enum HdrMode { Off, Look, LookPlus, Hdr10 }
public enum AudioMode { Off, Enhance, Lossless, Lossless192, Mastering, Manual, Dolby51 }
// 黑白风格档位：数值与界面下拉索引一一对应
public enum GrayStyle { Off = 0, Natural = 1, SoftGrey = 2, Hard = 3, Deep = 4, Film = 5, Warm = 6 }

/// <summary>多段剪辑里保留的一段（源视频时间，秒）。</summary>
public sealed class ClipSegment
{
    public double Start { get; set; }
    public double End { get; set; }
}

public sealed class ProcessOptions
{
    // 多段剪辑：按列表顺序保留这些片段再拼成一个视频；为空或等于整段原片就不剪
    public List<ClipSegment> Clips { get; set; } = new();
    public string InputPath { get; set; }
    public VideoInfo Info { get; set; }
    // m4s 视频分片配套的音频 m4s 路径（B站缓存 video.m4s + audio.m4s 无损合成 MP4 用）
    public string M4sAudioPath { get; set; } = "";

    public BlurMode Blur { get; set; } = BlurMode.Temporal;
    public int BlurStrength { get; set; } = 60;
    public int BlurAngle { get; set; } = 0;

    public bool Upscale { get; set; } = true;
    public int TargetWidth { get; set; } = 3840;
    public int TargetHeight { get; set; } = 2160;
    public int Sharpness { get; set; } = 55;

    public bool FpsEnabled { get; set; } = true;
    public int TargetFps { get; set; } = 120;
    public FpsQuality FpsQuality { get; set; } = FpsQuality.Standard;

    // 黑白风格：Off=原色；其余为不同影调预设（去色后按档位做对比/颗粒/暗角/棕褐）
    public GrayStyle GrayStyle { get; set; } = GrayStyle.Off;

    // 兼容旧调用与旧设置：读写 GrayStyle，不再单独保存布尔
    public bool Grayscale
    {
        get => GrayStyle != GrayStyle.Off;
        set
        {
            if (!value) GrayStyle = GrayStyle.Off;
            else if (GrayStyle == GrayStyle.Off) GrayStyle = GrayStyle.Natural;
        }
    }

    public static string GrayStyleName(GrayStyle s) => s switch
    {
        GrayStyle.Natural => "黑白·普通",
        GrayStyle.SoftGrey => "黑白·淡",
        GrayStyle.Hard => "黑白·黑得狠",
        GrayStyle.Deep => "黑白·最浓",
        GrayStyle.Film => "黑白·老电影",
        GrayStyle.Warm => "老照片发黄",
        _ => "原色"
    };

    public EncodeCodec Codec { get; set; } = EncodeCodec.H264;
    public OutFormat OutputFormat { get; set; } = OutFormat.Mp4;
    public AccelMode Accel { get; set; } = AccelMode.Auto;
    // 运行期探测到可用的硬编编码器名（h264_qsv / h264_nvenc / h264_amf ...）
    public HashSet<string> AvailableHw { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public QualityPreset Quality { get; set; } = QualityPreset.High;
    public HdrMode Hdr { get; set; } = HdrMode.Off;
    // 视频码率（kbps），0 = 自动按规格估算
    public int VideoBitrateKbps { get; set; } = 0;
    // 音频模式：Off=AAC 192k 原样；Enhance=音频超分增强 AAC 320k；Lossless=音频超分增强 + ALAC 无损 24bit/96kHz
    public AudioMode Audio { get; set; } = AudioMode.Off;

    // ---- 手动音频滑块（0~100；低音/高音 50=中性） ----
    public int AudioDenoise { get; set; } = 0;
    public int AudioBass { get; set; } = 50;
    public int AudioTreble { get; set; } = 50;
    public int AudioCompress { get; set; } = 0;
    public int AudioLoudness { get; set; } = 50;
    public int AudioPreset { get; set; } = 0;     // 0=无；1~9 音效预设
    public int AudioVolume { get; set; } = 50;    // 50=0dB；0~100 对应 -12~+12dB

    public double StartSeconds { get; set; } = 0;
    public double LimitSeconds { get; set; } = 0;
    // 编码线程数，0 = 自动（ffmpeg 默认）
    public int Threads { get; set; } = 0;

    // ---- 画面剪辑（独立 ffmpeg 滤镜，非照搬剪辑软件） ----
    public int Rotation { get; set; } = 0;        // 0 / 90 / 180 / 270
    public bool FlipH { get; set; }
    public bool FlipV { get; set; }
    public double CropScale { get; set; } = 1.0; // 1.0=不裁剪；0.6~0.95 中心放大裁剪
    public double Speed { get; set; } = 1.0;     // 0.5~2.0
    public bool Reverse { get; set; }
    public string OutputDirectory { get; set; }
    public string OutputPath { get; set; }

    // ---- 字幕 / 文字（drawtext） ----
    public string SubtitleText { get; set; } = "";
    public int SubtitleSize { get; set; } = 24;
    public string SubtitleColor { get; set; } = "white";
    public int SubtitlePos { get; set; } = 3;   // 0左上 1右上 2居中 3左下 4右下

    // ---- 图片水印（overlay） ----
    public string WatermarkPath { get; set; } = "";
    public double WatermarkScale { get; set; } = 0.20; // 水印宽占画面宽比例
    public int WatermarkPos { get; set; } = 1;        // 0左上 1右上 2居中 3左下 4右下
    public double WatermarkOpacity { get; set; } = 0.85;
}

public sealed class EncoderPlan
{
    public List<string> VideoFilters { get; } = new();
    public List<string> VideoArgs { get; } = new();
    public bool UseQsv { get; set; }
    // 硬件解码（QSV）：解码在核显上做，帧回内存后继续走滤镜/CPU 编码
    public bool HwDecode { get; set; }
    public string HwEncoder { get; set; }
    public bool NeedInterp { get; set; }
    public bool NeedDownsample { get; set; }
    public bool NeedScale { get; set; }
    public int TmixFrames { get; set; } = 1;
    public double DblurRadius { get; set; }
    public int OutWidth { get; set; }
    public int OutHeight { get; set; }
    public double FinalFps { get; set; }
    public string CodecName { get; set; }
    public string PixelFormat { get; set; } = "yuv420p";
    public bool IsHdr10 { get; set; }
    public int TargetBitrateKbps { get; set; }
}

public struct ProgressInfo
{
    public double Seconds;
    public double Duration;
    public double Speed;
    public double Fps;
    public int Frame;
    public bool IsEnd;
}

public sealed class RunResult
{
    public string OutputPath { get; set; }
    public bool UsedQsv { get; set; }
    public bool RetriedCpu { get; set; }
    public TimeSpan Elapsed { get; set; }
    public EncoderPlan Plan { get; set; }
}

public static class FfmpegService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    // SDR→PQ 转换的参考白（nit）。100 会让 PQ 中灰压得过低（实测观感亮度只有原片 75%），
    // 500 时归一化亮度约 52.6%，与 SDR 原片（约 50%）基本齐平，普通屏幕播放不再发暗。
    private const int HdrReferenceNits = 500;
    public static string LastLogPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "last_run.log");

    private static readonly object CurrentLock = new();
    private static Process _currentProcess;
    private static string _currentOutput;

    // 任务中断/窗口被关闭时同步收尾：结束 ffmpeg、删除写了一半的输出文件和临时缩略图
    public static void AbortCurrentAndCleanup()
    {
        Process p;
        string path;
        lock (CurrentLock)
        {
            p = _currentProcess;
            path = _currentOutput;
            _currentProcess = null;
            _currentOutput = null;
        }
        try { if (p != null) { if (!p.HasExited) p.Kill(true); p.WaitForExit(1200); } } catch { }
        if (!string.IsNullOrEmpty(path))
        {
            for (int i = 0; i < 8; i++)
            {
                TryDelete(path);
                if (!File.Exists(path)) break;
                Thread.Sleep(150);
            }
        }
        CleanupTemp();
    }

    public static void CleanupTemp()
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
            if (!Directory.Exists(dir)) return;
            foreach (var pattern in new[] { "thumb_*.*", "live_*.*", "clip_*.*" })
                foreach (var f in Directory.GetFiles(dir, pattern)) TryDelete(f);
        }
        catch { }
    }

    // 结束本工具自己拉起的辅助进程（ffmpeg/ffprobe/yt-dlp），避免关窗后残留在后台
    public static void KillHelperProcesses()
    {
        string binDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "bin");
        string appDir = AppContext.BaseDirectory ?? "";
        foreach (var name in new[] { "ffmpeg", "ffprobe", "ffplay", "yt-dlp" })
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); } catch { continue; }
            foreach (var p in procs)
            {
                try
                {
                    string path = null;
                    try { path = p.MainModule?.FileName; } catch { }
                    if (string.IsNullOrEmpty(path)) continue;
                    if (!path.StartsWith(binDir, StringComparison.OrdinalIgnoreCase) &&
                        !(appDir.Length > 0 && path.StartsWith(appDir, StringComparison.OrdinalIgnoreCase))) continue;
                    try { if (!p.HasExited) p.Kill(true); } catch { }
                    try { p.WaitForExit(800); } catch { }
                }
                catch { }
                finally { try { p.Dispose(); } catch { } }
            }
        }
    }

    // 启动时清扫上一次异常退出留下的孤儿进程；若已有别的实例在跑就不动，避免踩到正在处理的任务
    public static void KillOrphanHelpers()
    {
        try
        {
            string myName = Process.GetCurrentProcess().ProcessName;
            int same = 0;
            try { same = Process.GetProcessesByName(myName).Length; } catch { same = 1; }
            if (same > 1) return;
        }
        catch { }
        KillHelperProcesses();
    }

    // ── 跨平台（Windows / macOS / Linux）────────────────────────────────
    // 处理核心本身没有平台依赖，只有三件事要区分：引擎文件名（Windows 带 .exe）、
    // 内嵌资源名（Windows 用 ffmpeg.exe，其它平台用 ffmpeg.bin）、解包后要加可执行权限。
    internal static readonly bool IsWinHost = OperatingSystem.IsWindows();

    internal static string ExeName(string baseName) => IsWinHost ? baseName + ".exe" : baseName;

    internal static void MakeExecutable(string path)
    {
        if (IsWinHost) return;
        try
        {
            File.SetUnixFileMode(path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch { }
    }

    // Windows 宿主读 "ffmpeg.exe"；其它平台读 "ffmpeg.bin"（工程里按目标平台内嵌各自的二进制）
    internal static Stream OpenEngineResource(Assembly asm, string baseName)
        => asm.GetManifestResourceStream(baseName + ".exe") ?? asm.GetManifestResourceStream(baseName + ".bin");

    // 外找：可执行文件旁边、tools 目录、以及系统 PATH
    internal static string FindExternalEngine(string baseName)
    {
        string file = ExeName(baseName);
        string appDir = AppContext.BaseDirectory;
        foreach (var candidate in new[]
                 {
                     Path.Combine(appDir, file),
                     Path.Combine(appDir, "tools", file),
                     Path.Combine(appDir, "..", "tools", file)
                 })
        {
            if (File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        try
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(Path.PathSeparator))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                var candidate = Path.Combine(dir.Trim('"', ' '), file);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }
        catch { }
        return null;
    }

    public static string EnsureFfmpeg()
    {
        string baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "bin");
        Directory.CreateDirectory(baseDir);
        string exePath = Path.Combine(baseDir, ExeName("ffmpeg"));
        string markerPath = Path.Combine(baseDir, "ffmpeg.version");

        var asm = Assembly.GetExecutingAssembly();
        using var res = OpenEngineResource(asm, "ffmpeg");
        if (res != null)
        {
            // marker 只认引擎文件本身（长度），不认程序版本号。
            // 以前 marker 里带版本号，等于每次升级完第一次启动都要把几十 MB 的 ffmpeg 重新写一遍盘，启动白白慢十几秒。
            string marker = $"ffmpeg|{res.Length}";
            bool ok = File.Exists(exePath) && File.Exists(markerPath) &&
                      new FileInfo(exePath).Length == res.Length &&
                      File.ReadAllText(markerPath).Trim() == marker;
            if (!ok)
            {
                string tmp = exePath + "." + Environment.ProcessId + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    res.CopyTo(fs);
                }
                try
                {
                    File.Move(tmp, exePath, true);
                }
                catch
                {
                    try { File.Delete(tmp); } catch { }
                    // 另一个实例正在占用旧二进制时，回退到已存在的完整文件
                    if (File.Exists(exePath) && new FileInfo(exePath).Length == res.Length) return exePath;
                    throw;
                }
                File.WriteAllText(markerPath, marker);
            }
            MakeExecutable(exePath);
            return exePath;
        }

        string ext = FindExternalEngine("ffmpeg");
        if (!string.IsNullOrEmpty(ext)) return ext;
        throw new FileNotFoundException("找不到内置的 FFmpeg 处理引擎。");
    }

    public static string EnsureYtDlp()
    {
        string baseDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "bin");
        Directory.CreateDirectory(baseDir);
        string exePath = Path.Combine(baseDir, ExeName("yt-dlp"));
        string markerPath = Path.Combine(baseDir, "yt-dlp.version");

        var asm = Assembly.GetExecutingAssembly();
        using var res = OpenEngineResource(asm, "yt-dlp");
        if (res != null)
        {
            // 同 ffmpeg：marker 不绑程序版本，升级后不再重写一遍
            string marker = $"yt-dlp|{res.Length}";
            bool ok = File.Exists(exePath) && File.Exists(markerPath) &&
                      new FileInfo(exePath).Length == res.Length &&
                      File.ReadAllText(markerPath).Trim() == marker;
            if (!ok)
            {
                string tmp = exePath + "." + Environment.ProcessId + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                {
                    res.CopyTo(fs);
                }
                try
                {
                    File.Move(tmp, exePath, true);
                }
                catch
                {
                    try { File.Delete(tmp); } catch { }
                    if (File.Exists(exePath) && new FileInfo(exePath).Length == res.Length) return exePath;
                    throw;
                }
                File.WriteAllText(markerPath, marker);
            }
            MakeExecutable(exePath);
            return exePath;
        }

        string ext = FindExternalEngine("yt-dlp");
        if (!string.IsNullOrEmpty(ext)) return ext;
        throw new FileNotFoundException("找不到内置的在线下载引擎（yt-dlp）。");
    }


    // 清晰度：0 最佳 / 1 1080P / 2 720P / 3 480P
    private static string FormatSelector(int quality) => quality switch
    {
        1 => "bv*[height<=1080]+ba/b[height<=1080]/best",
        2 => "bv*[height<=720]+ba/b[height<=720]/best",
        3 => "bv*[height<=480]+ba/b[height<=480]/best",
        _ => "bv*+ba/best"
    };

    public static async Task<OnlineVideoInfo> ProbeOnlineAsync(string ytDlp, string url, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ytDlp,
            Arguments = $"--no-playlist --no-warnings --skip-download -J {Quote(url)}",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动在线解析进程。");
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(30000);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException("解析视频超时，请检查链接或网络。");
        }
        string json = await outTask.ConfigureAwait(false);
        string err = await errTask.ConfigureAwait(false);
        if (p.ExitCode != 0) throw new InvalidOperationException("解析失败：" + Tail(err, 6));
        return ParseOnlineJson(json, url);
    }

    private static OnlineVideoInfo ParseOnlineJson(string json, string url)
    {
        var info = new OnlineVideoInfo { Url = url };
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidOperationException("解析结果为空。");
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("title", out var t)) info.Title = t.GetString() ?? "";
        if (root.TryGetProperty("duration", out var d) && d.TryGetDouble(out var dur)) info.Duration = dur;
        int maxH = 0;
        if (root.TryGetProperty("formats", out var fmts))
        {
            foreach (var f in fmts.EnumerateArray())
            {
                if (f.TryGetProperty("height", out var h) && h.TryGetInt32(out var hh) && hh > maxH) maxH = hh;
            }
        }
        info.MaxHeight = maxH;
        return info;
    }

    public static async Task<string> DownloadOnlineAsync(string ytDlp, string ffmpeg, string url, int quality,
        string outDir, Action<double> onProgress, CancellationToken ct)
    {
        Directory.CreateDirectory(outDir);
        string binDir = Path.GetDirectoryName(ffmpeg) ?? outDir;
        string selector = FormatSelector(quality);
        string outTmpl = Path.Combine(outDir, "%(title)s [%(id)s].%(ext)s");
        string args = $"--no-playlist --no-warnings --merge-output-format mp4 --ffmpeg-location {Quote(binDir)} " +
                      $"-f {Quote(selector)} -o {Quote(outTmpl)} {Quote(url)}";

        var psi = new ProcessStartInfo
        {
            FileName = ytDlp,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动下载进程。");

        var errLines = new Queue<string>();
        var lk = new object();
        p.ErrorDataReceived += (s, e) =>
        {
            if (e.Data == null) return;
            lock (lk) { errLines.Enqueue(e.Data); while (errLines.Count > 120) errLines.Dequeue(); }
            var m = Regex.Match(e.Data, @"(\d+(?:\.\d+)?)\s*%");
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var pc))
                onProgress?.Invoke(Math.Clamp(pc, 0, 100));
        };
        p.BeginErrorReadLine();
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw;
        }
        await outTask.ConfigureAwait(false);
        string errTxt;
        lock (lk) errTxt = string.Join("\n", errLines);
        if (p.ExitCode != 0) throw new InvalidOperationException("下载失败：" + Tail(errTxt, 10));

        var mp4 = Directory.GetFiles(outDir, "*.mp4")
            .OrderByDescending(f => File.GetLastWriteTime(f)).FirstOrDefault();
        if (mp4 == null) throw new InvalidOperationException("下载完成但未找到输出视频。");
        return mp4;
    }

    public static async Task<bool> ProbeQsvAsync(string ffmpeg) =>
        await ProbeEncoderAsync(ffmpeg, "h264_qsv").ConfigureAwait(false);

    private static string HwCachePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "hwcache.txt");

    /// <summary>
    /// 上次探测到的硬件编码器（引擎文件没换过就直接用，省掉每次启动连开三个 ffmpeg 进程的几秒）。
    /// 返回 null 表示没缓存或缓存失效，需要重新探测。
    /// </summary>
    public static HashSet<string> LoadHwCache(string ffmpeg)
    {
        try
        {
            string p = HwCachePath;
            if (!File.Exists(p)) return null;
            string key = new FileInfo(ffmpeg).Length.ToString();
            string line = File.ReadAllText(p).Trim();
            if (!line.StartsWith(key + "|", StringComparison.Ordinal)) return null;
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in line.Substring(key.Length + 1).Split(',', StringSplitOptions.RemoveEmptyEntries))
                set.Add(s.Trim());
            return set;
        }
        catch { return null; }
    }

    public static void SaveHwCache(string ffmpeg, IEnumerable<string> available)
    {
        try
        {
            string p = HwCachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(p));
            string key = new FileInfo(ffmpeg).Length.ToString();
            File.WriteAllText(p, key + "|" + string.Join(",", available ?? Array.Empty<string>()));
        }
        catch { }
    }

    public static async Task<bool> ProbeEncoderAsync(string ffmpeg, string encoder)
    {
        string args = $"-hide_banner -loglevel error -f lavfi -i color=black:s=256x144:r=30:d=0.2 -c:v {encoder} -global_quality 25 -f null -";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(15000);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> ExtractThumbnailAsync(string ffmpeg, string input, string outputPath, double seekSeconds)
    {
        string clean = null;
        if (IsM4sInput(input))
        {
            int skip = FindMp4BoxStart(input);
            if (skip > 0) { try { clean = MakeCleanM4sCopy(input, skip); input = clean; } catch { clean = null; } }
        }
        try
        {
            string vf = "scale=352:204:force_original_aspect_ratio=decrease,pad=352:204:(ow-iw)/2:(oh-ih)/2:black";
            string args = "-hide_banner -loglevel error -y " +
                          (seekSeconds > 0.05 ? "-ss " + seekSeconds.ToString("0.##", Inv) + " " : "") +
                          "-i " + Quote(input) + " -frames:v 1 -vf \"" + vf + "\" -q:v 4 " + Quote(outputPath);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(20000);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            return p.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (clean != null) TryDelete(clean);
        }
    }

    // 保存当前画面原分辨率截图（JPG/PNG 都支持，不缩放）
    public static async Task<bool> ExtractSnapshotAsync(string ffmpeg, string input, string outputPath, double seekSeconds)
    {
        string clean = null;
        if (IsM4sInput(input))
        {
            int skip = FindMp4BoxStart(input);
            if (skip > 0) { try { clean = MakeCleanM4sCopy(input, skip); input = clean; } catch { clean = null; } }
        }
        try
        {
            string ext = Path.GetExtension(outputPath).ToLowerInvariant();
            string quality = ext == ".png" ? "" : " -q:v 2";
            string args = "-hide_banner -loglevel error -y " +
                          (seekSeconds > 0.05 ? "-ss " + seekSeconds.ToString("0.###", Inv) + " " : "") +
                          "-i " + Quote(input) + " -frames:v 1" + quality + " " + Quote(outputPath);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return false;
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(30000);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            return p.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (clean != null) TryDelete(clean);
        }
    }

    // 把指定时间段抽成 jpg 帧序列，供片段预览轮播；返回按序排序后的帧文件列表
    public static async Task<List<string>> ExtractFrameSequenceAsync(string ffmpeg, string input, double start, double length, double fps, int outWidth, string outDir)
    {
        string clean = null;
        if (IsM4sInput(input))
        {
            int skip = FindMp4BoxStart(input);
            if (skip > 0) { try { clean = MakeCleanM4sCopy(input, skip); input = clean; } catch { clean = null; } }
        }
        try
        {
            Directory.CreateDirectory(outDir);
            foreach (var old in Directory.GetFiles(outDir, "frame_*.jpg"))
            {
                try { File.Delete(old); } catch { }
            }
            string vf = $"fps={fps.ToString("0.#", Inv)},scale={outWidth}:-1:flags=lanczos";
            string pattern = Path.Combine(outDir, "frame_%03d.jpg");
            string args = "-hide_banner -loglevel error -y " +
                          (start > 0.05 ? "-ss " + start.ToString("0.###", Inv) + " " : "") +
                          "-i " + Quote(input) + " -t " + length.ToString("0.###", Inv) +
                          " -vf \"" + vf + "\" -q:v 4 " + Quote(pattern);
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var p = Process.Start(psi);
            if (p == null) return new List<string>();
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(60000);
            try
            {
                await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                return new List<string>();
            }
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            if (p.ExitCode != 0) return new List<string>();
            return Directory.GetFiles(outDir, "frame_*.jpg").OrderBy(x => x).ToList();
        }
        catch
        {
            return new List<string>();
        }
        finally
        {
            if (clean != null) TryDelete(clean);
        }
    }

    public static async Task<VideoInfo> ProbeAsync(string ffmpeg, string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("视频文件不存在：" + path);
        if (IsM4sInput(path))
        {
            int skip = FindMp4BoxStart(path);
            if (skip > 0)
            {
                string clean = MakeCleanM4sCopy(path, skip);
                try
                {
                    var r = await ProbeCoreAsync(ffmpeg, clean).ConfigureAwait(false);
                    // 对外还是报用户原来那个 m4s 文件的名字和大小
                    r.Path = path;
                    r.FileName = Path.GetFileName(path);
                    r.SizeBytes = new FileInfo(path).Length;
                    return r;
                }
                finally { TryDelete(clean); }
            }
        }
        return await ProbeCoreAsync(ffmpeg, path).ConfigureAwait(false);
    }

    private static async Task<VideoInfo> ProbeCoreAsync(string ffmpeg, string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("视频文件不存在：" + path);
        string args = "-hide_banner -i " + Quote(path);
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动视频信息读取进程。");
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(20000);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw new TimeoutException("读取视频信息超时。");
        }
        await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
        string text = (await errTask.ConfigureAwait(false)) + "\n" + (await outTask.ConfigureAwait(false));
        return ParseProbe(text, path);
    }

    private static VideoInfo ParseProbe(string text, string path)
    {
        var info = new VideoInfo
        {
            Path = path,
            FileName = Path.GetFileName(path),
            SizeBytes = new FileInfo(path).Length,
            Fps = 30
        };

        var durMatch = Regex.Match(text, @"Duration:\s*(\d+):(\d+):(\d+(?:\.\d+)?)");
        if (durMatch.Success)
        {
            info.Duration = int.Parse(durMatch.Groups[1].Value, Inv) * 3600.0 +
                            int.Parse(durMatch.Groups[2].Value, Inv) * 60.0 +
                            double.Parse(durMatch.Groups[3].Value, Inv);
        }

        string videoLine = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Contains("Stream #") && line.Contains("Video:"))
            {
                if (line.Contains("attached pic")) continue;
                videoLine = line;
                break;
            }
        }
        if (videoLine == null) throw new InvalidOperationException("没有在文件中找到视频画面，请选择有效的视频文件。");

        var codecMatch = Regex.Match(videoLine, @"Video:\s*([A-Za-z0-9_]+)");
        string codec = codecMatch.Success ? codecMatch.Groups[1].Value : "未知";
        info.Codec = DisplayCodec(codec);
        string lowLine = videoLine.ToLowerInvariant();
        // 只认真正的 HDR 传递函数（PQ / HLG）；BT.2020 只是广色域，普通 SDR 片也会带，不能据此判成 HDR
        if (lowLine.Contains("smpte2084") || lowLine.Contains("arib-std-b67"))
        {
            info.IsHdr = true;
            info.HdrTransfer = lowLine.Contains("arib-std-b67") ? "arib-std-b67" : "smpte2084";
        }

        var dims = Regex.Match(videoLine, @"(?<![\d])(\d{2,5})x(\d{2,5})(?![\d])");
        if (!dims.Success) throw new InvalidOperationException("无法识别视频分辨率。");
        int w = int.Parse(dims.Groups[1].Value, Inv);
        int h = int.Parse(dims.Groups[2].Value, Inv);

        double rotation = 0;
        var rotM = Regex.Match(text, @"rotation of\s+(-?\d+(?:\.\d+)?)\s+degrees", RegexOptions.IgnoreCase);
        if (rotM.Success)
        {
            double.TryParse(rotM.Groups[1].Value, NumberStyles.Float, Inv, out rotation);
        }
        else
        {
            var rotM2 = Regex.Match(text, @"rotate\s*:\s*(-?\d+)", RegexOptions.IgnoreCase);
            if (rotM2.Success) double.TryParse(rotM2.Groups[1].Value, NumberStyles.Float, Inv, out rotation);
        }
        if (((int)Math.Round(Math.Abs(rotation)) % 180) == 90)
        {
            (w, h) = (h, w);
        }
        info.Width = w;
        info.Height = h;

        var fpsM = Regex.Match(videoLine, @"(\d+(?:\.\d+)?)\s*fps");
        if (!fpsM.Success) fpsM = Regex.Match(videoLine, @"(\d+(?:\.\d+)?)\s*tbr");
        if (fpsM.Success)
        {
            double.TryParse(fpsM.Groups[1].Value, NumberStyles.Float, Inv, out double fps);
            if (fps > 0.1 && fps < 1000) info.Fps = fps;
        }

        foreach (var raw in text.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            if (line.Contains("Stream #") && line.Contains("Audio:"))
            {
                info.HasAudio = true;
                var am = Regex.Match(line, @"Audio:\s*([A-Za-z0-9_]+)");
                if (am.Success) info.AudioCodec = am.Groups[1].Value.ToUpperInvariant();
                break;
            }
        }
        return info;
    }

    private static string DisplayCodec(string codec)
    {
        switch (codec.ToLowerInvariant())
        {
            case "h264": return "H.264";
            case "hevc": return "H.265 / HEVC";
            case "vp9": return "VP9";
            case "vp8": return "VP8";
            case "av1": return "AV1";
            case "mpeg4": return "MPEG-4";
            case "prores": return "ProRes";
            case "wmv3": return "WMV";
            case "mjpeg": return "MJPEG";
            default: return codec.ToUpperInvariant();
        }
    }

    // 黑白影调链：全部使用 YUV 原生、带 SIMD 优化的滤镜，不用 curves/lut（会转 RGB，低配机器直接掉速）。
    // 灰度只剩亮度一个通道，暗部最容易被 8bit 量化出色带，所以柔和/高对比档补一层轻 gradfun 抖动。
    private static void AddGrayChain(EncoderPlan plan, GrayStyle style)
    {
        plan.VideoFilters.Add("hue=s=0");
        switch (style)
        {
            case GrayStyle.SoftGrey:   // 高级灰：压低对比、提亮中间调，保留全部细节，适合人像和风景
                plan.VideoFilters.Add("eq=contrast=0.92:brightness=0.012:gamma=1.02");
                plan.VideoFilters.Add("gradfun=strength=0.8:radius=12");
                break;
            case GrayStyle.Hard:       // 硬朗：高对比 + 压暗阴影，冲击力强，适合建筑、纪实
                plan.VideoFilters.Add("eq=contrast=1.45:gamma=0.88");
                plan.VideoFilters.Add("gradfun=strength=1.1:radius=16");
                break;
            case GrayStyle.Deep:       // 浓郁：黑压到接近纯黑，灰阶收窄，像冲印出来的黑白照片
                plan.VideoFilters.Add("eq=contrast=1.62:gamma=0.82:brightness=-0.02");
                plan.VideoFilters.Add("gradfun=strength=1.2:radius=20");
                break;
            case GrayStyle.Film:       // 胶片：颗粒 + 轻暗角，模拟电影黑白胶片
                plan.VideoFilters.Add("eq=contrast=1.20:gamma=0.95");
                plan.VideoFilters.Add("noise=alls=12:allf=t+u");
                plan.VideoFilters.Add("vignette=angle=PI/5:mode=forward");
                break;
            case GrayStyle.Warm:       // 暖调棕褐：去色后提红压蓝，做出棕褐单色调
                plan.VideoFilters.Add("eq=contrast=1.10");
                plan.VideoFilters.Add("colorbalance=rs=0.16:rm=0.12:rh=0.07:bs=-0.14:bm=-0.10:bh=-0.06");
                break;
            default:                   // 自然黑白：提对比、压一点中间调，默认就不发灰
                plan.VideoFilters.Add("eq=contrast=1.18:gamma=0.95");
                break;
        }
    }

    public static EncoderPlan BuildPlan(ProcessOptions o, bool qsvAvailable, bool forceCpu)
    {
        if (o.Info == null) throw new InvalidOperationException("尚未载入视频信息。");
        if (o.OutputFormat == OutFormat.Mp3 && !o.Info.HasAudio)
            throw new InvalidOperationException("这个文件里没有音频轨，没法转成 MP3。换一个带声音的文件试试。");
        var inv = Inv;
        var plan = new EncoderPlan();
        double srcFps = o.Info.Fps > 0.05 ? o.Info.Fps : 30.0;

        double targetFps = srcFps;
        if (o.FpsEnabled)
        {
            if (o.TargetFps > srcFps + 0.05)
            {
                plan.NeedInterp = true;
                targetFps = o.TargetFps;
            }
            else if (o.TargetFps < srcFps - 0.05)
            {
                plan.NeedDownsample = true;
                targetFps = o.TargetFps;
            }
        }
        plan.FinalFps = targetFps;

        // 转 90/270° 后画面宽高互换，后续画布方向、放大尺寸都要按互换后的有效宽高算
        bool rot90 = o.Rotation == 90 || o.Rotation == 270;
        int effW = rot90 ? o.Info.Height : o.Info.Width;
        int effH = rot90 ? o.Info.Width : o.Info.Height;
        int outW = effW, outH = effH;
        int canvasW = outW, canvasH = outH;
        if (o.Upscale)
        {
            bool portrait = effH > effW;
            canvasW = portrait ? o.TargetHeight : o.TargetWidth;
            canvasH = portrait ? o.TargetWidth : o.TargetHeight;
            outW = canvasW;
            outH = canvasH;
            plan.NeedScale = effW != canvasW || effH != canvasH;
        }
        plan.OutWidth = outW;
        plan.OutHeight = outH;

        bool hdr10 = o.Hdr == HdrMode.Hdr10;
        bool srcHdr = o.Info.IsHdr;
        bool keepHdr = hdr10 && srcHdr;
        bool convertHdr = hdr10 && !srcHdr;
        plan.IsHdr10 = hdr10;
        plan.PixelFormat = hdr10 ? "yuv420p10le" : "yuv420p";

        // ---- 1. 统一像素格式（在源分辨率上完成，开销最小）
        plan.VideoFilters.Add("format=" + (keepHdr ? "yuv420p10le" : "yuv420p"));

        // ---- 1.2 黑白影调：先在源分辨率去色（放大量后再做会成倍费时），再按档位叠影调
        if (o.GrayStyle != GrayStyle.Off) AddGrayChain(plan, o.GrayStyle);

        // ---- 1.5 画面剪辑：翻转 → 旋转 → 中心裁剪（源分辨率上完成） ----
        if (o.FlipH) plan.VideoFilters.Add("hflip");
        if (o.FlipV) plan.VideoFilters.Add("vflip");
        switch (o.Rotation)
        {
            // 90/270° 要把输出画布也换成互换后的宽高，不然转过去的画面超出画布被裁掉
            case 90: plan.VideoFilters.Add("rotate=PI/2:ow=ih:oh=iw"); break;
            case 180: plan.VideoFilters.Add("rotate=PI"); break;
            case 270: plan.VideoFilters.Add("rotate=-PI/2:ow=ih:oh=iw"); break;
        }
        if (o.CropScale < 0.99)
        {
            string f = Math.Clamp(o.CropScale, 0.6, 0.98).ToString("0.###", inv);
            plan.VideoFilters.Add($"crop=iw*{f}:ih*{f}");
        }
        if (Math.Abs(o.Speed - 1.0) > 0.01)
        {
            double sp = Math.Clamp(o.Speed, 0.5, 2.0);
            plan.VideoFilters.Add($"setpts=PTS/{sp.ToString("0.###", inv)}");
        }
        if (o.Reverse)
        {
            // reverse 滤镜要把整段视频的帧全缓存在内存里，4K 长片必然爆内存。
            // 这里按帧字节数预估，超过 2GB 就明确拒绝，而不是让 ffmpeg 直接把内存吃光。
            double dur = o.LimitSeconds > 0.01 ? o.LimitSeconds
                : Math.Max(0, (o.Info?.Duration ?? 0));
            double frameBytes = (double)o.Info.Width * o.Info.Height * 1.5 * (keepHdr ? 2 : 1);
            double needGb = dur * srcFps * frameBytes / 1073741824.0;
            if (needGb > 2.0)
            {
                throw new InvalidOperationException(
                    $"「倒放」要把整段画面缓存在内存里，这段约需 {needGb:0.#} GB 内存，肯定会卡死或崩溃。\n" +
                    "请先用「处理范围」截短（建议 30 秒以内）再倒放。");
            }
            plan.VideoFilters.Add("reverse");
        }

        // ---- 2. HDR 观感增强：源分辨率下直接做高对比 + 广色域观感（几乎不增加耗时）
        bool grayOn = o.GrayStyle != GrayStyle.Off;
        if (o.Hdr == HdrMode.Look && !srcHdr)
        {
            // 只用 YUV 原生、SIMD 加速的 eq 调色：提高对比/饱和度并略微压暗阴影，接近 HDR 的高动态观感；
            // curves 会触发 RGB 转换并严重拖慢速度，这里不用。黑白模式下饱和度已无意义，省掉这步。
            plan.VideoFilters.Add(grayOn
                ? "eq=contrast=1.10:gamma=0.95"
                : "eq=saturation=1.28:contrast=1.10:gamma=0.95");
        }
        else if (o.Hdr == HdrMode.LookPlus && !srcHdr)
        {
            // 强效 HDR 观感：更高饱和/对比 + 暗部加深 + 高光提亮，画面更通透抓眼
            plan.VideoFilters.Add(grayOn
                ? "eq=contrast=1.20:gamma=0.90:brightness=0.02"
                : "eq=saturation=1.48:contrast=1.20:gamma=0.90:brightness=0.02");
        }
        else if (o.Hdr == HdrMode.Off && !grayOn)
        {
            // 没开 HDR 观感时补一点基础鲜艳度，原片直接出容易显得发灰发寡（黑白模式不需要）
            plan.VideoFilters.Add("eq=saturation=1.10:contrast=1.03");
        }

        // ---- 3. 方向模糊在源分辨率上完成（放大后再做代价极高，观感等价）
        if (o.Blur == BlurMode.Directional && o.BlurStrength > 0)
        {
            double s = Math.Clamp(o.BlurStrength / 100.0, 0.0, 1.0);
            plan.DblurRadius = Math.Max(1.0, s * 60.0 * o.Info.Width / 1920.0);
            plan.VideoFilters.Add($"dblur=angle={Math.Clamp(o.BlurAngle, 0, 360).ToString(inv)}:radius={plan.DblurRadius.ToString("0.##", inv)}:planes=7");
        }

        // ---- 4. 细节锐化提前到源分辨率（原先在 4K 120fps 上做 CAS 占了一半以上总耗时）
        if (o.Upscale)
        {
            double cas = Math.Clamp(o.Sharpness / 100.0 * 0.9, 0.0, 0.95);
            if (cas >= 0.02)
            {
                plan.VideoFilters.Add($"cas=strength={cas.ToString("0.00", inv)}:planes=1");
            }
        }

        // ---- 5. 帧率转换 & 时间模糊
        bool temporal = o.Blur == BlurMode.Temporal && o.BlurStrength > 0;
        double blurS = temporal ? Math.Clamp(o.BlurStrength / 100.0, 0.0, 1.0) : 0.0;
        // 快门曝光时长（占帧间隔比例）：强度越高拖影越长，上限放宽到 0.30s
        double exposure = Math.Min(0.30, 0.04 + blurS * 0.30);
        // 时间混合在插帧之前、源帧率上做（帧数少 3~4 倍），避免在高帧率流上反复混帧
        int tmixSrcFrames = temporal ? Math.Clamp((int)Math.Round(srcFps * exposure) + 1, 2, 20) : 1;

        // 先做源帧率时间混合，再做插帧
        if (temporal && tmixSrcFrames >= 2)
        {
            plan.TmixFrames = tmixSrcFrames;
            plan.VideoFilters.Add($"tmix=frames={tmixSrcFrames}:planes=7");
        }

        if (plan.NeedInterp)
        {
            if (o.FpsQuality == FpsQuality.Blend)
            {
                plan.VideoFilters.Add($"minterpolate=fps={o.TargetFps}:mi_mode=blend");
            }
            else
            {
                string mci = o.FpsQuality == FpsQuality.High
                    ? $"minterpolate=fps={o.TargetFps}:mi_mode=mci:mc_mode=obmc:me_mode=bilat:me=epzs:mb_size=16:search_param=24:vsbmc=0:scd=fdiff"
                    : $"minterpolate=fps={o.TargetFps}:mi_mode=mci:mc_mode=obmc:me_mode=0:me=epzs:mb_size=16:search_param=8:vsbmc=0:scd=fdiff";
                plan.VideoFilters.Add(mci);
            }
        }
        else if (plan.NeedDownsample)
        {
            plan.VideoFilters.Add($"fps={o.TargetFps}");
        }

        // ---- 6. 放大：zscale(zimg) Lanczos 多线程缩放，比 swscale Lanczos 快 2~3 倍
        if (o.Upscale && plan.NeedScale)
        {
            FitSize(effW, effH, canvasW, canvasH, out int fw, out int fh);
            string scaler = o.Quality == QualityPreset.Ultra ? "lanczos" : "bicubic";
            plan.VideoFilters.Add($"zscale=w={fw}:h={fh}:filter={scaler}");
            if (fw != canvasW || fh != canvasH)
            {
                plan.VideoFilters.Add($"pad={canvasW}:{canvasH}:(ow-iw)/2:(oh-ih)/2:black");
            }
            plan.VideoFilters.Add("setsar=1");
        }

        // ---- 6.5 字幕 / 文字（drawtext，挂在成品画布上，字号随成品分辨率） ----
        if (!string.IsNullOrWhiteSpace(o.SubtitleText))
        {
            string esc = EscDrawtext(o.SubtitleText.Trim());
            string posX, posY;
            switch (o.SubtitlePos)
            {
                case 0: posX = "24"; posY = "24"; break;
                case 1: posX = "w-tw-24"; posY = "24"; break;
                case 2: posX = "(w-tw)/2"; posY = "(h-th)/2"; break;
                case 3: posX = "24"; posY = "h-th-24"; break;
                default: posX = "w-tw-24"; posY = "h-th-24"; break;
            }
            int fs = Math.Clamp(o.SubtitleSize, 10, 120);
            // Windows 交给 fontconfig 按字体名找雅黑（已验证可用）；macOS/Linux 没有雅黑，
            // 改用找到的字体文件，否则中文会变成方块。
            string fontArg = "font=Microsoft YaHei";
            if (!IsWinHost)
            {
                string fontPath = FindFontFile();
                if (!string.IsNullOrEmpty(fontPath)) fontArg = "fontfile=" + EscFilterPath(fontPath);
            }
            string dt = "drawtext=expansion=none:" + fontArg + ":text=" + esc
                + ":fontsize=" + fs.ToString(inv)
                + ":fontcolor=" + o.SubtitleColor + ":borderw=1:bordercolor=black"
                + ":x=" + posX + ":y=" + posY;
            plan.VideoFilters.Add(dt);
        }

        // ---- 7. HDR10：SDR 源转 BT.2020 + PQ 10-bit；源本身是 HDR 则保持 10-bit 直通
        if (convertHdr)
        {
            plan.VideoFilters.Add("zscale=primariesin=bt709:transferin=bt709:matrixin=bt709:rangein=limited:p=bt2020:t=smpte2084:m=bt2020nc:r=limited:npl=" + HdrReferenceNits);
            plan.VideoFilters.Add("format=yuv420p10le");
        }
        else if (keepHdr)
        {
            plan.VideoFilters.Add("format=yuv420p10le");
        }

        ResolveBackend(o, forceCpu, hdr10, qsvAvailable, out bool useHw, out string hwEnc);
        plan.UseQsv = useHw;
        plan.HwEncoder = hwEnc;
        int targetKbps = ResolveBitrateKbps(o, outW, outH, targetFps);
        // 12GB 成片体积保护：按实际输出时长反推允许的最高码率，防止长片顶破 B站 12GB 上限
        double clipDur = o.LimitSeconds > 0.01 ? o.LimitSeconds
            : Math.Max(0, (o.Info?.Duration ?? 0) - o.StartSeconds);
        double effSec = clipDur / Math.Max(0.1, Math.Clamp(o.Speed, 0.5, 2.0));
        const double MaxOutputGb = 11.5; // 给音频/容器留余量，硬上限 12GB
        double maxBySizeKbps = effSec > 1 ? MaxOutputGb * 8.0 * 1024.0 / effSec * 1000.0 : 250000;
        // 注意：Math.Clamp 在 min > max 时会抛 ArgumentException（超长视频反推出的码率上限可能低于 1000）
        int kbpsCap = (int)Math.Min(250000, maxBySizeKbps);
        if (kbpsCap < 1000) kbpsCap = 1000;
        targetKbps = Math.Clamp(targetKbps, 1000, kbpsCap);
        plan.TargetBitrateKbps = targetKbps;
        // CBR 恒定码率：目标=上限=下限，码率顶在设定值，简单画面也不降码率
        int maxKbps = targetKbps;
        int minKbps = targetKbps;
        int bufKbps = targetKbps;

        string cpuPreset = o.Quality switch
        {
            QualityPreset.Balanced => "ultrafast",
            QualityPreset.Ultra => "fast",
            _ => "superfast"
        };

        bool isAvi = o.OutputFormat == OutFormat.Avi;
        bool isWebm = o.OutputFormat == OutFormat.Webm;
        bool isGifEnc = o.OutputFormat == OutFormat.Gif;
        if (isGifEnc)
        {
            // GIF：gif 编码器，无音频；调色板在滤镜段追加
            plan.CodecName = "gif";
            plan.VideoArgs.AddRange(new[] { "-c:v", "gif" });
        }
        else if (isAvi)
        {
            // AVI 兼容性优先：mpeg4 part 2 + 8-bit，不套 H.264/H.265 的 profile/tag/x265 参数
            plan.CodecName = "mpeg4";
            plan.VideoArgs.AddRange(new[]
            {
                "-c:v", "mpeg4",
                "-b:v", $"{targetKbps}k",
                "-maxrate", $"{maxKbps}k",
                "-minrate", $"{minKbps}k",
                "-bufsize", $"{bufKbps}k",
                "-pix_fmt", "yuv420p"
            });
        }
        else if (isWebm)
        {
            // WebM：VP9 + 8-bit，row-mt 让多核并行提速
            plan.CodecName = "libvpx-vp9";
            plan.VideoArgs.AddRange(new[]
            {
                "-c:v", "libvpx-vp9",
                "-b:v", $"{targetKbps}k",
                "-pix_fmt", "yuv420p",
                "-row-mt", "1"
            });
        }
        else if (hdr10)
        {
            // Intel HD 520 核显不支持 HEVC 10-bit 编码（驱动返回 ENOSYS），10-bit 编码只能用 x265；
            // 但解码可以交给核显：QSV 硬解 + hwdownload 回内存后再做滤镜与 10-bit 编码。
            // 限制：HD520 的 QSV 无法把 10bit 帧下载回内存（nv12/p010le 都失败），所以源本身是 HDR 时必须走 CPU 软解。
            if (qsvAvailable && !forceCpu && o.Accel != AccelMode.Cpu && !keepHdr)
            {
                plan.HwDecode = true;
                plan.VideoFilters.Insert(0, "hwdownload,format=nv12");
            }
            string xfer = keepHdr && !string.IsNullOrEmpty(o.Info.HdrTransfer) ? o.Info.HdrTransfer : "smpte2084";
            string hPreset = o.Quality == QualityPreset.Balanced ? "veryfast" : (o.Quality == QualityPreset.Ultra ? "medium" : "fast");
            string hCrf = o.Quality == QualityPreset.Ultra ? "17" : (o.Quality == QualityPreset.Balanced ? "23" : "20");
            string master = keepHdr
                ? ""
                : ":master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1):max-cll=1000,500";
            string xparams = $"log-level=error:hdr10-opt=1:colorprim=bt2020:transfer={xfer}:colormatrix=bt2020nc{master}:vbv-cbr=1:vbv-maxrate={targetKbps}:vbv-bufsize={targetKbps}";
            plan.CodecName = "libx265 10bit HDR10";
            plan.VideoArgs.AddRange(new[] { "-c:v", "libx265", "-preset", hPreset });
            if (o.VideoBitrateKbps > 0)
            {
                plan.VideoArgs.AddRange(new[] { "-b:v", $"{targetKbps}k", "-maxrate", $"{maxKbps}k", "-minrate", $"{minKbps}k", "-bufsize", $"{bufKbps}k" });
            }
            else
            {
                plan.VideoArgs.AddRange(new[] { "-crf", hCrf });
            }
            plan.VideoArgs.AddRange(new[]
            {
                "-pix_fmt", "yuv420p10le",
                "-profile:v", "main10",
                "-tag:v", "hvc1",
                "-x265-params", xparams,
                "-color_primaries", "bt2020",
                "-color_trc", xfer,
                "-colorspace", "bt2020nc",
                "-color_range", "tv"
            });
        }
        else if (!string.IsNullOrEmpty(plan.HwEncoder))
        {
            plan.CodecName = plan.HwEncoder;
            plan.VideoArgs.AddRange(new[]
            {
                "-c:v", plan.HwEncoder,
                "-b:v", $"{targetKbps}k",
                "-maxrate", $"{maxKbps}k",
                "-minrate", $"{minKbps}k",
                "-bufsize", $"{bufKbps}k",
                "-pix_fmt", "nv12"
            });
            if (o.Codec == EncodeCodec.HEVC) plan.VideoArgs.AddRange(new[] { "-tag:v", "hvc1" });
        }
        else
        {
            if (o.Codec == EncodeCodec.H264)
            {
                plan.CodecName = "libx264";
                plan.VideoArgs.AddRange(new[]
                {
                    "-c:v", "libx264",
                    "-preset", cpuPreset,
                    "-b:v", $"{targetKbps}k",
                    "-maxrate", $"{maxKbps}k",
                    "-minrate", $"{minKbps}k",
                    "-bufsize", $"{bufKbps}k",
                    "-pix_fmt", "yuv420p",
                    "-profile:v", "high",
                    "-x264-params", "nal_hrd=cbr"
                });
            }
            else
            {
                plan.CodecName = "libx265";
                plan.VideoArgs.AddRange(new[]
                {
                    "-c:v", "libx265",
                    "-preset", cpuPreset,
                    "-b:v", $"{targetKbps}k",
                    "-maxrate", $"{maxKbps}k",
                    "-minrate", $"{minKbps}k",
                    "-bufsize", $"{bufKbps}k",
                    "-pix_fmt", "yuv420p",
                    "-tag:v", "hvc1",
                    "-x265-params", $"log-level=error:vbv-cbr=1:vbv-maxrate={targetKbps}:vbv-bufsize={targetKbps}"
                });
            }
        }
        return plan;
    }

    private static void ResolveBackend(ProcessOptions o, bool forceCpu, bool hdr10, bool qsvAvailable,
        out bool useHw, out string hwEnc)
    {
        useHw = false; hwEnc = null;
        if (o.Accel == AccelMode.Cpu || forceCpu || hdr10) return;

        static string H264(AccelMode b) => b switch
        {
            AccelMode.Qsv => "h264_qsv",
            AccelMode.Nvenc => "h264_nvenc",
            AccelMode.Amf => "h264_amf",
            _ => null
        };
        static string Hevc(AccelMode b) => b switch
        {
            AccelMode.Qsv => "hevc_qsv",
            AccelMode.Nvenc => "hevc_nvenc",
            AccelMode.Amf => "hevc_amf",
            _ => null
        };

        AccelMode picked = o.Accel;
        if (picked == AccelMode.Auto)
        {
            picked = AccelMode.Cpu;
            foreach (var b in new[] { AccelMode.Qsv, AccelMode.Nvenc, AccelMode.Amf })
            {
                if (o.AvailableHw.Contains(H264(b))) { picked = b; break; }
            }
        }
        if (picked == AccelMode.Cpu) return;
        if (!o.AvailableHw.Contains(H264(picked))) return; // 指定的后端不可用 → 回退 CPU
        useHw = true;
        hwEnc = o.Codec == EncodeCodec.HEVC ? Hevc(picked) : H264(picked);
    }

    private static void FitSize(int sw, int sh, int maxW, int maxH, out int fw, out int fh)
    {
        double scale = Math.Min((double)maxW / sw, (double)maxH / sh);
        fw = Math.Max(2, ((int)Math.Round(sw * scale)) & ~1);
        fh = Math.Max(2, ((int)Math.Round(sh * scale)) & ~1);
        if (fw > maxW) fw = maxW & ~1;
        if (fh > maxH) fh = maxH & ~1;
    }

    private static int ResolveBitrateKbps(ProcessOptions o, int outW, int outH, double targetFps)
    {
        if (o.VideoBitrateKbps > 0) return Math.Clamp(o.VideoBitrateKbps, 1000, 250000);
        int longSide = Math.Max(outW, outH);
        int baseKbps = longSide >= 3000 ? 45000 : (longSide >= 2400 ? 22000 : (longSide >= 1800 ? 12000 : 7000));
        double fpsFactor = targetFps <= 35 ? 1.0 : Math.Min(1.6, 1.0 + 0.25 * Math.Log(targetFps / 30.0, 2.0));
        double qFactor = o.Quality == QualityPreset.Balanced ? 0.75 : (o.Quality == QualityPreset.Ultra ? 1.35 : 1.0);
        int kbps = (int)Math.Round(baseKbps * fpsFactor * qFactor / 1000.0) * 1000;
        return Math.Clamp(kbps, 3000, 150000);
    }

    // 音频超分/增强：高带宽重采样 + 低频/中频/高频扩展 + 动态压缩 + 立体声加宽 + 限幅
    private static string BuildAudioFilter(int sampleRate) =>
        $"aresample={sampleRate}:filter_size=128:cutoff=0.99," +
        "highpass=f=20,bass=g=2.5:f=100," +
        "equalizer=f=3000:t=q:w=1.4:g=1.6,equalizer=f=10000:t=q:w=2:g=2.2," +
        "treble=g=3.5:f=10000,aexciter=amount=1.5:drive=3:freq=8000:blend=1," +
        "acompressor=threshold=0.08:ratio=2:attack=8:release=150:makeup=1.1," +
        "stereowiden=delay=24:feedback=0.32:crossfeed=0.4:drymix=0.82,alimiter=limit=0.95";

    // 母带级无损链：FFT 轻降噪 + 宽频 EQ + 激励 + 轻压缩保动态 + 响度标准化，192kHz 母带规格
    private static string BuildMasterFilter(int sampleRate) =>
        $"aresample={sampleRate}:filter_size=128:cutoff=0.99," +
        "afftdn=nr=8,highpass=f=25," +
        "equalizer=f=80:t=q:w=1.2:g=1.2,equalizer=f=3000:t=q:w=1.4:g=1.0,equalizer=f=10000:t=q:w=2:g=1.6," +
        "aexciter=amount=1.2:drive=2.5:freq=8500:blend=1," +
        "acompressor=threshold=0.15:ratio=1.5:attack=12:release=200:makeup=1.0," +
        "alimiter=limit=0.95,loudnorm=I=-16:TP=-1.5:LRA=11";

    // 母带精修：FFT 降噪 → 高低通/EQ → 压缩 → 限幅 → EBU R128 响度标准化（独立滤镜链，非抄 Audacity）
    private static string BuildMasteringFilter(int sampleRate) =>
        $"aresample={sampleRate}:filter_size=128:cutoff=0.99," +
        "afftdn=nr=10,highpass=f=30," +
        "bass=g=2:f=100,treble=g=2.5:f=10000,equalizer=f=3000:t=q:w=1.4:g=1.2,aexciter=amount=1.5:drive=3:freq=8500:blend=1," +
        "acompressor=threshold=0.1:ratio=3:attack=10:release=180:makeup=1.2," +
        "alimiter=limit=0.95,loudnorm=I=-16:TP=-1.5:LRA=11";

    // 手动调音：降噪 / 高低音 / 压缩 / 响度全部由滑块决定，0 或中性档不加入对应滤镜
    private static string BuildManualFilter(int den, int bass, int treb, int comp, int loud)
    {
        var p = new List<string> { "aresample=48000:filter_size=128:cutoff=0.99" };
        if (den > 0) p.Add($"afftdn=nr={Math.Clamp(den, 1, 30)}");
        double bg = (bass - 50) / 5.0;
        if (Math.Abs(bg) > 0.05) p.Add($"bass=g={bg.ToString("0.##", Inv)}:f=100");
        double tg = (treb - 50) / 5.0;
        if (Math.Abs(tg) > 0.05) p.Add($"treble=g={tg.ToString("0.##", Inv)}:f=10000");
        if (comp > 0)
        {
            double ratio = 1.0 + comp / 25.0; // 1~5
            p.Add($"acompressor=threshold=0.12:ratio={ratio.ToString("0.#", Inv)}:attack=10:release=180:makeup=1.1");
        }
        double lufs = -24 + loud / 100.0 * 10.0; // 0~100 → -24~-14 LUFS
        p.Add($"loudnorm=I={lufs.ToString("0.#", Inv)}:TP=-1.5:LRA=11");
        return string.Join(",", p);
    }

    // 音效预设：1~9，曲线为独立编写的 ffmpeg 均衡/环绕/混响/激励组合（非照搬播放器）
    private static string BuildPresetFilter(int id) => id switch
    {
        1 => "stereowiden=delay=28:feedback=0.45:crossfeed=0.5:drymix=0.72,haas=side_gain=1.4:left_delay=8:right_delay=11:middle_source=mid,extrastereo=m=1.3,aecho=0.85:0.5:45|95:0.2|0.12,equalizer=f=3000:t=q:w=1.4:g=1.0,volume=1.15,alimiter=limit=0.95", // 3D 环绕（强）
        2 => "lowshelf=g=6:f=200,bass=g=4:f=90,equalizer=f=200:t=q:w=1.2:g=-2,treble=g=-2:f=10000",          // 超重低音
        3 => "aecho=0.8:0.7:40:0.3,equalizer=f=1000:t=q:w=1.2:g=2,equalizer=f=3000:t=q:w=1.5:g=1",          // 浴室
        4 => "aecho=0.8:0.6:80:0.4,equalizer=f=2000:t=q:w=1.5:g=1.5,aexciter=amount=1.5:drive=3:freq=9000:blend=1", // 音乐厅
        5 => "bandpass=f=1700:width_type=h:width=3000,equalizer=f=2000:t=q:w=1.2:g=1.5",                  // 听筒
        6 => "equalizer=f=800:t=q:w=1.4:g=1,equalizer=f=3000:t=q:w=1.5:g=1.2",                            // 钢琴
        7 => "bass=g=2.5:f=120,equalizer=f=4000:t=q:w=1.4:g=2,aexciter=amount=1.5:drive=3:freq=8500:blend=1", // 流行时尚
        8 => "lowshelf=g=3:f=150,equalizer=f=800:t=q:w=1.3:g=1.5,treble=g=-1:f=12000",                  // 蓝调
        9 => "equalizer=f=300:t=q:w=1.4:g=-2,equalizer=f=3500:t=q:w=1.3:g=2.5,equalizer=f=6000:t=q:w=2:g=1.5,aexciter=amount=2:drive=3.5:freq=9500:blend=1", // 清澈人声
        _ => null
    };
    private static string ComposeAudioFilter(string baseFilter, double speed, bool reverse)
    {
        var parts = new List<string>();
        if (reverse) parts.Add("areverse");
        if (Math.Abs(speed - 1.0) > 0.01)
        {
            double sp = Math.Clamp(speed, 0.5, 2.0);
            parts.Add($"atempo={sp.ToString("0.###", Inv)}");
        }
        if (!string.IsNullOrEmpty(baseFilter)) parts.AddRange(baseFilter.Split(','));
        return string.Join(",", parts);
    }

    public static string BuildArguments(ProcessOptions o, EncoderPlan plan)
    {
        var sb = new StringBuilder();
        if (o.StartSeconds > 0.01) sb.Append("-ss ").Append(o.StartSeconds.ToString("0.###", Inv)).Append(' ');
        // 走硬件编码时显式用 d3d11va 硬件解码，把解码也交给核显；CPU 路线保留 auto 兜底
        string hwaccel;
        if (plan.HwDecode) hwaccel = "-hwaccel qsv -hwaccel_output_format qsv";
        else if (plan.UseQsv) hwaccel = "-hwaccel d3d11va";
        // 非 Windows（macOS / Linux）：不加 -hwaccel，交给 ffmpeg 纯软件解码。
        // 那边 -hwaccel auto 会选中 videotoolbox/vaapi 的硬件帧格式，遇到深色滤镜链常报
        // "Impossible to convert between formats"，宁可慢一点也不要出错。
        else if (!IsWinHost) hwaccel = "";
        else hwaccel = "-hwaccel auto";
        sb.Append("-hide_banner -nostdin -y ").Append(hwaccel).Append(" -progress pipe:1 -nostats -i ").Append(Quote(o.InputPath));
        bool hasWm = !string.IsNullOrWhiteSpace(o.WatermarkPath);
        bool isGif = o.OutputFormat == OutFormat.Gif;
        bool isMp3 = o.OutputFormat == OutFormat.Mp3;
        if (hasWm) sb.Append(" -i ").Append(Quote(o.WatermarkPath));

        if (isMp3)
        {
            // 只转音频：不 map 视频流、不加任何视频滤镜和视频编码参数，否则 -vf 配 -vn 会打架
            sb.Append(" -map 0:a:0? -vn");
        }
        else if (isGif && !hasWm)
        {
            string gchain = plan.VideoFilters.Count > 0 ? string.Join(",", plan.VideoFilters) + "," : "";
            gchain += "fps=12,scale=480:-1:flags=lanczos,split[a][b];[a]palettegen=stats_mode=diff[p];[b][p]paletteuse=dither=bayer:bayer_scale=3";
            sb.Append(" -vf ").Append(Quote(gchain));
            sb.Append(" -map 0:v:0 -an");
        }
        else if (hasWm)
        {
            // 没有视频滤镜时不能写 "copy"（那不是滤镜，filter_complex 会报 No such filter），用 null 透传
            string chain = plan.VideoFilters.Count > 0 ? string.Join(",", plan.VideoFilters) : "null";
            int wmW = Math.Max(8, (int)Math.Round(plan.OutWidth * o.WatermarkScale));
            string op = o.WatermarkOpacity.ToString("0.##", Inv);
            string ox, oy;
            switch (o.WatermarkPos)
            {
                case 0: ox = "24"; oy = "24"; break;
                case 1: ox = "main_w-overlay_w-24"; oy = "24"; break;
                case 2: ox = "(main_w-overlay_w)/2"; oy = "(main_h-overlay_h)/2"; break;
                case 3: ox = "24"; oy = "main_h-overlay_h-24"; break;
                default: ox = "main_w-overlay_w-24"; oy = "main_h-overlay_h-24"; break;
            }
            string fc = "[0:v]" + chain + "[main];[1:v]scale=" + wmW + ":-1,format=rgba,colorchannelmixer=aa=" + op + "[wm];[main][wm]overlay=" + ox + ":" + oy + "[out]";
            sb.Append(" -filter_complex ").Append(Quote(fc));
            sb.Append(" -map [out]");
            if (isGif) sb.Append(" -an"); else sb.Append(" -map 0:a:0?");
        }
        else if (plan.VideoFilters.Count > 0)
        {
            sb.Append(" -vf ").Append(Quote(string.Join(",", plan.VideoFilters)));
            sb.Append(" -map 0:v:0 -map 0:a:0?");
        }
        else
        {
            sb.Append(" -map 0:v:0 -map 0:a:0?");
        }
        if (o.Threads > 0) sb.Append(" -threads ").Append(o.Threads);
        if (!isMp3) foreach (var a in plan.VideoArgs) sb.Append(' ').Append(Arg(a));
        bool hasAudio = o.Info != null && o.Info.HasAudio;
        // 源视频本身没有音轨时，选了音频增强/音效/音量/MP3 不能悄悄跳过——直接说清楚
        if (!hasAudio && !isGif &&
            (isMp3 || o.Audio != AudioMode.Off || o.AudioPreset > 0 || Math.Abs(o.AudioVolume - 50) > 0.05))
            throw new InvalidOperationException("这个视频没有声音，音频超分、音效预设和音量调节做不了；把「音频超分」和音效改回「关闭 / 原声」再处理。");
        string baseAf = o.Audio switch
        {
            AudioMode.Lossless => BuildAudioFilter(96000),
            AudioMode.Lossless192 => BuildMasterFilter(192000),
            AudioMode.Enhance => BuildAudioFilter(48000),
            AudioMode.Mastering => BuildMasteringFilter(48000),
            AudioMode.Manual => BuildManualFilter(o.AudioDenoise, o.AudioBass, o.AudioTreble, o.AudioCompress, o.AudioLoudness),
            // 杜比 5.1：先把任意源规整成立体声，再上混成 5.1（中置/环绕取镜像，低频取和的一半），
            // 这样才能被 eac3 编码器接受，B站投稿页也才会出现「杜比音效」开关。
            AudioMode.Dolby51 => "aformat=channel_layouts=stereo,pan=5.1|FL=c0|FR=c1|FC=0.707*c0+0.707*c1|LFE=0.5*c0+0.5*c1|BL=0.707*c0|BR=0.707*c1",
            _ => null
        };
        if (o.AudioPreset > 0 && o.Audio != AudioMode.Manual) baseAf = BuildPresetFilter(o.AudioPreset);
        var afParts = ComposeAudioFilter(baseAf, o.Speed, o.Reverse).Split(',', StringSplitOptions.RemoveEmptyEntries).ToList();
        double volDb = (o.AudioVolume - 50) / 4.0;
        if (Math.Abs(volDb) > 0.05) afParts.Add($"volume={volDb.ToString("0.#", Inv)}dB");
        string af = string.Join(",", afParts);
        bool isAviAudio = o.OutputFormat == OutFormat.Avi;
        bool isWebmAudio = o.OutputFormat == OutFormat.Webm;
        // 杜比 5.1 是 6 声道 E-AC-3，只能装进 MP4 / MKV / MOV；其它容器明确报错，不做静默降级
        if (o.Audio == AudioMode.Dolby51 &&
            o.OutputFormat is OutFormat.Webm or OutFormat.Mp3 or OutFormat.Avi or OutFormat.Gif)
            throw new InvalidOperationException("杜比 5.1 音轨只能装进 MP4 / MKV / MOV，当前输出格式装不下，换一个再处理。");
        if (isMp3)
        {
            if (!string.IsNullOrEmpty(af)) sb.Append(" -af ").Append(Quote(af));
            // MP3 顶格 320kbps（libmp3lame 的上限），不要用 VBR 让码率飘；
            // 无损/母带音频链会把采样率抬到 96k/192k，libmp3lame 不支持，统一转回 48kHz 再压
            sb.Append(" -c:a libmp3lame -b:a 320k -ar 48000");
        }
        else if (isAviAudio)
        {
            if (hasAudio && !string.IsNullOrEmpty(af)) sb.Append(" -af ").Append(Quote(af));
            sb.Append(" -c:a libmp3lame -b:a 320k");
        }
        else if (isWebmAudio)
        {
            if (hasAudio && !string.IsNullOrEmpty(af)) sb.Append(" -af ").Append(Quote(af));
            sb.Append(" -c:a libopus -b:a 320k");
        }
        else if (hasAudio && !isGif)
        {
            if (!string.IsNullOrEmpty(af)) sb.Append(" -af ").Append(Quote(af));
            if (o.Audio == AudioMode.Lossless) sb.Append(" -c:a flac -sample_fmt s32 -compression_level 3 -ar 96000 -ac 2");
            else if (o.Audio == AudioMode.Lossless192) sb.Append(" -c:a flac -sample_fmt s32 -compression_level 3 -ar 192000 -ac 2");
            // 杜比 5.1：E-AC-3 / 48kHz / 6 声道 / 640kbps —— 对上 B站「杜比全景声」投稿要求（5.1、48k、320k 以上）
            else if (o.Audio == AudioMode.Dolby51) sb.Append(" -c:a eac3 -b:a 640k -ar 48000 -ac 6");
            else if (o.Audio == AudioMode.Off)
            {
                // 原声不加工：没挂任何滤镜/音量调整时直接复制原音轨，避免二次压缩
                if (string.IsNullOrEmpty(af)) sb.Append(" -c:a copy");
                else sb.Append(" -c:a aac -b:a 320k -ar 48000 -ac 2");
            }
            else sb.Append(" -c:a aac -b:a 320k -ar 48000 -ac 2");
        }
        // MP4/MOV 把 moov 头放到文件开头（faststart），没音轨的视频也一样加，在线播放不用等整个下完
        if (o.OutputFormat is OutFormat.Mp4 or OutFormat.Mov) sb.Append(" -movflags +faststart");
        if (o.LimitSeconds > 0.01) sb.Append(" -t ").Append(o.LimitSeconds.ToString("0.###", Inv));
        sb.Append(' ').Append(Quote(o.OutputPath));
        return sb.ToString();
    }

    /// <summary>是不是 B站缓存的 m4s 分片（.m4s）：走「视频分片 + 音频分片直接合成 MP4」，不跑滤镜也不重压。</summary>
    public static bool IsM4sInput(string path) =>
        !string.IsNullOrWhiteSpace(path) && string.Equals(Path.GetExtension(path), ".m4s", StringComparison.OrdinalIgnoreCase);

    // B站缓存的 m4s 开头常带几个垃圾字节（实测是 9 个 '0'），ffmpeg 会报 Invalid data 打不开。
    // 找到真正 mp4 盒子（ftyp）的起点，把前面的垃圾剥掉就能正常读；正常文件返回 0。
    public static int FindMp4BoxStart(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var buf = new byte[256];
            int n = fs.Read(buf, 0, buf.Length);
            for (int i = 4; i + 4 <= n; i++)
            {
                if (buf[i] == (byte)'f' && buf[i + 1] == (byte)'t' && buf[i + 2] == (byte)'y' && buf[i + 3] == (byte)'p')
                {
                    uint size = ((uint)buf[i - 4] << 24) | ((uint)buf[i - 3] << 16) | ((uint)buf[i - 2] << 8) | buf[i - 1];
                    if (size >= 8 && size <= 4096) return i - 4;
                }
            }
        }
        catch { }
        return 0;
    }

    // 只判断这个 m4s 是不是「纯音频分片」（B站缓存的音频 m4s）：有音频流、没有画面流
    public static async Task<bool> IsAudioOnlyM4sAsync(string ffmpeg, string path)
    {
        string clean = null;
        try
        {
            string p = path;
            int skip = FindMp4BoxStart(path);
            if (skip > 0) { clean = MakeCleanM4sCopy(path, skip); p = clean; }
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = "-hide_banner -i " + Quote(p),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var proc = Process.Start(psi);
            if (proc == null) return false;
            var errTask = proc.StandardError.ReadToEndAsync();
            var outTask = proc.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(20000);
            try { await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { try { proc.Kill(true); } catch { } }
            string text = (await errTask.ConfigureAwait(false)) + "\n" + (await outTask.ConfigureAwait(false));
            bool audio = false, video = false;
            foreach (var raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Contains("Stream #") && line.Contains("Audio:")) audio = true;
                if (line.Contains("Stream #") && line.Contains("Video:") && !line.Contains("attached pic")) video = true;
            }
            return audio && !video;
        }
        catch { return false; }
        finally { if (clean != null) TryDelete(clean); }
    }

    // 把 m4s 从真正 mp4 起点开始复制到临时文件（流式拷贝，不占内存），返回临时文件路径
    private static string MakeCleanM4sCopy(string path, int skip)
    {
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, "m4s_" + Guid.NewGuid().ToString("N") + ".mp4");
        using (var src = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var output = new FileStream(dst, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            src.Seek(skip, SeekOrigin.Begin);
            var buf = new byte[4 * 1024 * 1024];
            int r;
            while ((r = src.Read(buf, 0, buf.Length)) > 0) output.Write(buf, 0, r);
        }
        return dst;
    }

    public static string BuildOutputPath(ProcessOptions o)
    {
        string dir = string.IsNullOrWhiteSpace(o.OutputDirectory)
            ? (Path.GetDirectoryName(o.InputPath) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop))
            : o.OutputDirectory;
        string baseName = Path.GetFileNameWithoutExtension(o.InputPath);
        if (string.IsNullOrEmpty(baseName)) baseName = "视频";
        if (baseName.Length > 64) baseName = baseName.Substring(0, 64);

        var tags = new List<string>();
        if (o.Blur != BlurMode.Off) tags.Add("动态模糊");
        if (o.Upscale)
        {
            if (o.TargetHeight >= 4320) tags.Add("8K");
            else if (o.TargetHeight >= 2160) tags.Add("4K");
            else if (o.TargetHeight >= 1440) tags.Add("2K");
            else tags.Add("1080P");
        }
        if (o.FpsEnabled && o.Info != null && Math.Abs(o.TargetFps - o.Info.Fps) > 0.05) tags.Add($"{o.TargetFps}FPS");
        if (o.Hdr == HdrMode.Look) tags.Add("HDR增强");
        else if (o.Hdr == HdrMode.LookPlus) tags.Add("HDR强效");
        else if (o.Hdr == HdrMode.Hdr10) tags.Add("HDR10");
        if (o.StartSeconds > 0.01)
            tags.Add(o.LimitSeconds > 0.01
                ? $"{(int)Math.Round(o.StartSeconds)}-{o.StartSeconds + o.LimitSeconds:0.#}秒"
                : $"{(int)Math.Round(o.StartSeconds)}秒起");
        else if (o.LimitSeconds > 0.01) tags.Add($"前{(int)Math.Round(o.LimitSeconds)}秒");
        string stem = baseName + (tags.Count > 0 ? "_" + string.Join("_", tags) : "_超清导出");
        string ext = OutFormatExt.Ext(o.OutputFormat);

        string candidate = Path.Combine(dir, stem + "." + ext);
        int idx = 2;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, stem + "_" + idx + "." + ext);
            idx++;
        }
        return candidate;
    }

    public static string DescribePlan(ProcessOptions o, EncoderPlan p)
    {
        string fps = Math.Abs(p.FinalFps - Math.Round(p.FinalFps)) < 0.02
            ? $"{Math.Round(p.FinalFps):0} fps"
            : $"{p.FinalFps:0.##} fps";
        string hdrText = p.IsHdr10 ? " · HDR10" : "";
        string accelText = p.HwDecode ? "（GPU 硬解 + CPU 编码）"
            : (string.IsNullOrEmpty(p.HwEncoder) ? "（CPU）" : "（硬件加速）");
        return $"{p.OutWidth}×{p.OutHeight} · {fps} · {p.CodecName}{accelText}{hdrText}{(o.GrayStyle != GrayStyle.Off ? " · 黑白·" + ProcessOptions.GrayStyleName(o.GrayStyle) : "")}";
    }

    public static async Task<RunResult> RunAsync(string ffmpeg, ProcessOptions o, bool qsvAvailable,
        Action<ProgressInfo> onProgress, Action<string> onLog, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        if (string.IsNullOrWhiteSpace(o.OutputDirectory))
        {
            var srcDir = Path.GetDirectoryName(o.InputPath);
            o.OutputDirectory = !string.IsNullOrWhiteSpace(srcDir) ? srcDir
                : Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        }
        if (!string.IsNullOrWhiteSpace(o.OutputDirectory)) Directory.CreateDirectory(o.OutputDirectory);
        if (string.IsNullOrWhiteSpace(o.OutputPath))
        {
            o.OutputPath = BuildOutputPath(o);
        }

        double baseDuration = o.Info?.Duration ?? 0;
        // 进度时长要扣掉自定义片段的起点，再按变速折算，不然进度条和剩余时间算不准
        double duration = baseDuration;
        if (o.StartSeconds > 0.01 && duration > 0) duration -= o.StartSeconds;
        if (o.LimitSeconds > 0.01 && duration > 0) duration = Math.Min(duration, o.LimitSeconds);
        if (Math.Abs(o.Speed - 1.0) > 0.01 && duration > 0) duration /= Math.Clamp(o.Speed, 0.5, 2.0);
        if (duration <= 0) duration = 0;

        // m4s 分片：没勾任何效果时直接把画面和声音原样装进 MP4，不重新压制；
        // 勾了黑白/模糊/放大/补帧/剪辑等效果就走正常滤镜编码，先把分片重新封装成临时 MP4 再处理
        string m4sTemp = null;
        if (IsM4sInput(o.InputPath))
        {
            bool wantsEffects = o.GrayStyle != GrayStyle.Off
                || (o.Blur != BlurMode.Off && o.BlurStrength > 0)
                || o.Upscale || o.FpsEnabled || o.Hdr != HdrMode.Off
                || o.Audio != AudioMode.Off || o.AudioPreset > 0 || Math.Abs(o.AudioVolume - 50) > 0.05
                || HasClips(o)
                || o.StartSeconds > 0.01 || o.LimitSeconds > 0.01
                || o.Rotation != 0 || o.FlipH || o.FlipV || o.CropScale < 0.99
                || Math.Abs(o.Speed - 1.0) > 0.01 || o.Reverse
                || !string.IsNullOrWhiteSpace(o.SubtitleText)
                || !string.IsNullOrWhiteSpace(o.WatermarkPath);
            if (!wantsEffects)
                return await RunM4sRemuxAsync(ffmpeg, o, duration, onProgress, onLog, ct).ConfigureAwait(false);
            m4sTemp = await PrepareM4sForProcessAsync(ffmpeg, o, onLog, ct).ConfigureAwait(false);
            o.InputPath = m4sTemp;
        }

        // 多段剪辑：先按保留的片段剪出来拼成临时 MP4，再交给后面的滤镜/放大/补帧流程
        string clipsTemp = null;
        if (HasClips(o))
        {
            var segs = NormalizeClips(o.Clips, baseDuration > 0 ? baseDuration : double.MaxValue);
            if (segs.Count > 0)
            {
                double clipTotal = 0;
                foreach (var s in segs) clipTotal += Math.Max(0, s.End - s.Start);
                clipsTemp = await RunPreCutAsync(ffmpeg, o, segs, clipTotal, onProgress, onLog, ct).ConfigureAwait(false);
                o.InputPath = clipsTemp;
                o.Clips = new List<ClipSegment>();
                baseDuration = clipTotal;
                duration = baseDuration;
                if (o.StartSeconds > 0.01 && duration > 0) duration -= o.StartSeconds;
                if (o.LimitSeconds > 0.01 && duration > 0) duration = Math.Min(duration, o.LimitSeconds);
                if (Math.Abs(o.Speed - 1.0) > 0.01 && duration > 0) duration /= Math.Clamp(o.Speed, 0.5, 2.0);
                if (duration <= 0) duration = 0;
            }
        }

        bool retried = false;
        Exception lastError = null;
        try
        {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool forceCpu = attempt > 0;
            var plan = BuildPlan(o, qsvAvailable, forceCpu);
            string args = BuildArguments(o, plan);
            string filters = plan.VideoFilters.Count > 0 ? string.Join(",", plan.VideoFilters) : "(无)";
            onLog?.Invoke("输出计划: " + DescribePlan(o, plan));
            onLog?.Invoke("滤镜链: " + filters);
            onLog?.Invoke("命令: " + ffmpeg + " " + args);

            try
            {
                if (File.Exists(o.OutputPath))
                {
                    try { File.Delete(o.OutputPath); } catch { }
                }
                lock (CurrentLock) { _currentOutput = o.OutputPath; }
                var run = await RunOnceAsync(ffmpeg, args, duration, onProgress, onLog, ct).ConfigureAwait(false);
                bool success = run.ExitCode == 0 && File.Exists(o.OutputPath) && new FileInfo(o.OutputPath).Length > 1024;
                if (success)
                {
                    sw.Stop();
                    WriteLastLog(args, run.StdErr, null);
                    lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
                    return new RunResult
                    {
                        OutputPath = o.OutputPath,
                        UsedQsv = plan.UseQsv,
                        RetriedCpu = retried,
                        Elapsed = sw.Elapsed,
                        Plan = plan
                    };
                }

                string tail = Tail(run.StdErr, 14);
                string message = $"FFmpeg 处理失败（退出码 {run.ExitCode}）。";
                if (!string.IsNullOrWhiteSpace(tail)) message += "\n" + tail;
                lastError = new InvalidOperationException(message);
                WriteLastLog(args, run.StdErr, lastError.Message);
                onLog?.Invoke("处理失败: " + message);

                if ((plan.UseQsv || plan.HwDecode) && !ct.IsCancellationRequested && attempt == 0)
                {
                    retried = true;
                    onLog?.Invoke("硬件加速启动失败，自动切换为纯 CPU 重试一次…");
                    continue;
                }
                break;
            }
            catch (OperationCanceledException)
            {
                for (int i = 0; i < 6; i++) { TryDelete(o.OutputPath); if (!File.Exists(o.OutputPath)) break; Thread.Sleep(120); }
                lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
                CleanupTemp();
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex;
                WriteLastLog(args, "", ex.ToString());
                break;
            }
        }
        TryDelete(o.OutputPath);
        lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
        throw lastError ?? new InvalidOperationException("视频处理失败。");
        }
        finally
        {
            if (m4sTemp != null) TryDelete(m4sTemp);
            if (clipsTemp != null) TryDelete(clipsTemp);
        }
    }

    public static bool HasClips(ProcessOptions o)
    {
        if (o?.Clips == null || o.Clips.Count == 0) return false;
        double dur = o.Info?.Duration ?? 0;
        if (o.Clips.Count == 1)
        {
            var c = o.Clips[0];
            if (c.Start <= 0.05 && (dur <= 0 || c.End >= dur - 0.05)) return false; // 整段原片不算剪辑
        }
        return true;
    }

    public static List<ClipSegment> NormalizeClips(IEnumerable<ClipSegment> clips, double duration)
    {
        var res = new List<ClipSegment>();
        if (clips == null) return res;
        foreach (var c in clips)
        {
            if (c == null) continue;
            double s = Math.Max(0, c.Start);
            double e = c.End;
            if (duration > 0 && duration < double.MaxValue) e = Math.Min(e, duration);
            if (e - s > 0.05) res.Add(new ClipSegment { Start = s, End = e });
        }
        return res;
    }

    // 多段剪辑：trim + atrim 每段，再按列表顺序 concat 成一个临时 MP4
    private static async Task<string> RunPreCutAsync(string ffmpeg, ProcessOptions o, List<ClipSegment> segs,
        double totalDuration, Action<ProgressInfo> onProgress, Action<string> onLog, CancellationToken ct)
    {
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
        Directory.CreateDirectory(dir);
        string dst = Path.Combine(dir, "edit_" + Guid.NewGuid().ToString("N") + ".mp4");
        bool hasAudio = o.Info != null && o.Info.HasAudio;
        var parts = new StringBuilder();
        var labels = new StringBuilder();
        for (int i = 0; i < segs.Count; i++)
        {
            string s = segs[i].Start.ToString("0.###", CultureInfo.InvariantCulture);
            string e = segs[i].End.ToString("0.###", CultureInfo.InvariantCulture);
            // concat 要求每段的画面、声音成对挨着：v0,a0,v1,a1…
            parts.Append($"[0:v]trim=start={s}:end={e},setpts=PTS-STARTPTS[v{i}];");
            labels.Append($"[v{i}]");
            if (hasAudio)
            {
                parts.Append($"[0:a]atrim=start={s}:end={e},asetpts=PTS-STARTPTS[a{i}];");
                labels.Append($"[a{i}]");
            }
        }
        string fc;
        if (hasAudio)
            fc = parts.ToString() + labels + $"concat=n={segs.Count}:v=1:a=1[vout][aout]";
        else
            fc = parts.ToString() + labels + $"concat=n={segs.Count}:v=1:a=0[vout]";

        var args = new StringBuilder();
        args.Append("-hide_banner -nostdin -y -progress pipe:1 -nostats -i ").Append(Quote(o.InputPath));
        args.Append(" -filter_complex ").Append(Quote(fc));
        args.Append(" -map [vout]");
        if (hasAudio) args.Append(" -map [aout]");
        args.Append(" -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p");
        if (hasAudio) args.Append(" -c:a aac -b:a 192k");
        args.Append(" -movflags +faststart ").Append(Quote(dst));

        onLog?.Invoke($"剪辑：保留 {segs.Count} 段，先剪出来拼接（共 {totalDuration:0.###} 秒）…");
        var run = await RunOnceAsync(ffmpeg, args.ToString(), totalDuration, onProgress, onLog, ct).ConfigureAwait(false);
        bool ok = run.ExitCode == 0 && File.Exists(dst) && new FileInfo(dst).Length > 1024;
        if (!ok)
        {
            TryDelete(dst);
            throw new InvalidOperationException("剪辑拼接失败：" + Tail(run.StdErr, 10));
        }
        return dst;
    }

    // 带效果的 m4s：把画面分片和同目录音频分片原样重新封装成临时 MP4，交给正常滤镜编码流程
    private static async Task<string> PrepareM4sForProcessAsync(string ffmpeg, ProcessOptions o, Action<string> onLog, CancellationToken ct)
    {
        string audio = "";
        if (!string.IsNullOrWhiteSpace(o.M4sAudioPath) && File.Exists(o.M4sAudioPath) &&
            !string.Equals(Path.GetFullPath(o.M4sAudioPath), Path.GetFullPath(o.InputPath), StringComparison.OrdinalIgnoreCase))
            audio = o.M4sAudioPath;
        if (audio.Length == 0 && !(o.Info != null && o.Info.HasAudio))
        {
            try
            {
                string adir = Path.GetDirectoryName(o.InputPath) ?? "";
                string self = Path.GetFullPath(o.InputPath);
                var cands = Directory.Exists(adir)
                    ? Directory.GetFiles(adir, "*.m4s").Where(p => !string.Equals(Path.GetFullPath(p), self, StringComparison.OrdinalIgnoreCase)).ToArray()
                    : Array.Empty<string>();
                foreach (var f in cands)
                {
                    try { if (await IsAudioOnlyM4sAsync(ffmpeg, f).ConfigureAwait(false)) { audio = f; break; } }
                    catch { }
                }
            }
            catch { }
        }

        string cleanMain = null, cleanAudio = null;
        try
        {
            string mainFf = o.InputPath;
            int skipMain = FindMp4BoxStart(mainFf);
            if (skipMain > 0) { cleanMain = MakeCleanM4sCopy(mainFf, skipMain); mainFf = cleanMain; }
            string audioFf = "";
            if (audio.Length > 0)
            {
                audioFf = audio;
                int skipAudio = FindMp4BoxStart(audioFf);
                if (skipAudio > 0) { cleanAudio = MakeCleanM4sCopy(audioFf, skipAudio); audioFf = cleanAudio; }
            }
            string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
            Directory.CreateDirectory(dir);
            string dst = Path.Combine(dir, "m4s_src_" + Guid.NewGuid().ToString("N") + ".mp4");
            var sb = new StringBuilder();
            sb.Append("-hide_banner -nostdin -y -i ").Append(Quote(mainFf));
            if (audioFf.Length > 0)
            {
                sb.Append(" -i ").Append(Quote(audioFf));
                sb.Append(" -map 0:v:0? -map 1:a:0? -c copy");
            }
            else
            {
                sb.Append(" -map 0:v:0? -map 0:a:0? -c copy");
            }
            sb.Append(" -f mp4 ").Append(Quote(dst));
            onLog?.Invoke("m4s 分片先重新封装成临时 MP4，再套用所选效果…");
            var psi = new ProcessStartInfo
            {
                FileName = ffmpeg,
                Arguments = sb.ToString(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            if (p == null) throw new InvalidOperationException("m4s 分片处理失败：无法启动 FFmpeg。");
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            try { await p.WaitForExitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                try { p.Kill(true); } catch { }
                TryDelete(dst);
                throw;
            }
            await Task.WhenAll(outTask, errTask).ConfigureAwait(false);
            if (p.ExitCode != 0 || !File.Exists(dst) || new FileInfo(dst).Length < 1024)
            {
                TryDelete(dst);
                throw new InvalidOperationException("m4s 分片处理失败：" + Tail(errTask.Result, 10));
            }
            if (audioFf.Length > 0 && o.Info != null) o.Info.HasAudio = true;
            return dst;
        }
        finally
        {
            if (cleanMain != null) TryDelete(cleanMain);
            if (cleanAudio != null) TryDelete(cleanAudio);
        }
    }

    // B站缓存的 m4s 分片转 MP4：video.m4s 画面 + audio.m4s 声音，-c copy 原样装进 MP4，不重新压制、不掉画质
    private static async Task<RunResult> RunM4sRemuxAsync(string ffmpeg, ProcessOptions o, double duration,
        Action<ProgressInfo> onProgress, Action<string> onLog, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        string audio = "";
        if (!string.IsNullOrWhiteSpace(o.M4sAudioPath) && File.Exists(o.M4sAudioPath) &&
            !string.Equals(Path.GetFullPath(o.M4sAudioPath), Path.GetFullPath(o.InputPath), StringComparison.OrdinalIgnoreCase))
            audio = o.M4sAudioPath;
        // 命令行模式没传音频分片时，也自动在同目录里找只有声音的那个 m4s（B站缓存的音频分片）
        if (audio.Length == 0 && !(o.Info != null && o.Info.HasAudio))
        {
            try
            {
                string adir = Path.GetDirectoryName(o.InputPath) ?? "";
                string self = Path.GetFullPath(o.InputPath);
                var cands = Directory.Exists(adir)
                    ? Directory.GetFiles(adir, "*.m4s").Where(p => !string.Equals(Path.GetFullPath(p), self, StringComparison.OrdinalIgnoreCase)).ToArray()
                    : Array.Empty<string>();
                foreach (var f in cands)
                {
                    try
                    {
                        if (await IsAudioOnlyM4sAsync(ffmpeg, f).ConfigureAwait(false)) { audio = f; break; }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // B站的 m4s 往往带垃圾头，先剥掉复制到临时文件（流式拷贝），再交给 ffmpeg
        string cleanMain = null, cleanAudio = null;
        string mainFf = o.InputPath;
        int skipMain = FindMp4BoxStart(mainFf);
        if (skipMain > 0) { cleanMain = MakeCleanM4sCopy(mainFf, skipMain); mainFf = cleanMain; }
        string audioFf = "";
        if (audio.Length > 0)
        {
            audioFf = audio;
            int skipAudio = FindMp4BoxStart(audioFf);
            if (skipAudio > 0) { cleanAudio = MakeCleanM4sCopy(audioFf, skipAudio); audioFf = cleanAudio; }
        }

        var sb = new StringBuilder();
        sb.Append("-hide_banner -nostdin -y -progress pipe:1 -nostats -i ").Append(Quote(mainFf));
        if (audioFf.Length > 0)
        {
            sb.Append(" -i ").Append(Quote(audioFf));
            sb.Append(" -map 0:v:0? -map 1:a:0? -c copy");
        }
        else
        {
            sb.Append(" -map 0:v:0? -map 0:a:0? -c copy");
        }
        sb.Append(" -movflags +faststart -f mp4 ").Append(Quote(o.OutputPath));
        string args = sb.ToString();

        onLog?.Invoke(audio.Length > 0
            ? "m4s 合成 MP4：画面 " + Path.GetFileName(o.InputPath) + " + 声音 " + Path.GetFileName(audio) + "，原样装进去不重压"
            : "m4s 合成 MP4：只有一路 " + Path.GetFileName(o.InputPath) + "，原样装进去不重压");
        onLog?.Invoke("命令: " + ffmpeg + " " + args);

        if (File.Exists(o.OutputPath))
        {
            try { File.Delete(o.OutputPath); } catch { }
        }
        lock (CurrentLock) { _currentOutput = o.OutputPath; _currentProcess = null; }
        try
        {
            var run = await RunOnceAsync(ffmpeg, args, duration, onProgress, onLog, ct).ConfigureAwait(false);
            bool success = run.ExitCode == 0 && File.Exists(o.OutputPath) && new FileInfo(o.OutputPath).Length > 1024;
            if (!success)
            {
                string tail = Tail(run.StdErr, 14);
                string message = $"m4s 合成 MP4 失败（退出码 {run.ExitCode}）。";
                if (!string.IsNullOrWhiteSpace(tail)) message += "\n" + tail;
                WriteLastLog(args, run.StdErr, message);
                TryDelete(o.OutputPath);
                lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
                throw new InvalidOperationException(message);
            }
            sw.Stop();
            WriteLastLog(args, run.StdErr, null);
            lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
            return new RunResult
            {
                OutputPath = o.OutputPath,
                UsedQsv = false,
                RetriedCpu = false,
                Elapsed = sw.Elapsed,
                Plan = new EncoderPlan
                {
                    OutWidth = o.Info?.Width ?? 0,
                    OutHeight = o.Info?.Height ?? 0,
                    FinalFps = o.Info?.Fps ?? 30,
                    CodecName = "原样合成（不重压）",
                    TargetBitrateKbps = 0
                }
            };
        }
        catch (OperationCanceledException)
        {
            for (int i = 0; i < 6; i++) { TryDelete(o.OutputPath); if (!File.Exists(o.OutputPath)) break; Thread.Sleep(120); }
            lock (CurrentLock) { _currentOutput = null; _currentProcess = null; }
            CleanupTemp();
            throw;
        }
        finally
        {
            if (cleanMain != null) TryDelete(cleanMain);
            if (cleanAudio != null) TryDelete(cleanAudio);
        }
    }

    private static async Task<(int ExitCode, string StdErr)> RunOnceAsync(string ffmpeg, string args, double duration,
        Action<ProgressInfo> onProgress, Action<string> onLog, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 FFmpeg 处理引擎。");
        lock (CurrentLock) { _currentProcess = p; }

        var progress = new ProgressSnapshot { Duration = duration };
        var stderrLines = new Queue<string>();
        var stderrLock = new object();

        p.ErrorDataReceived += (s, e) =>
        {
            if (e.Data == null) return;
            lock (stderrLock)
            {
                stderrLines.Enqueue(e.Data);
                while (stderrLines.Count > 120) stderrLines.Dequeue();
            }
        };
        p.OutputDataReceived += (s, e) =>
        {
            if (e.Data == null) return;
            if (progress.Feed(e.Data, out var info))
            {
                try { onProgress?.Invoke(info); } catch { }
            }
        };

        p.BeginErrorReadLine();
        p.BeginOutputReadLine();

        using var reg = ct.Register(() =>
        {
            try { if (!p.HasExited) p.Kill(true); } catch { }
        });

        onProgress?.Invoke(new ProgressInfo { Seconds = 0, Duration = duration, Speed = 0, Fps = 0, Frame = 0 });

        try
        {
            await p.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // ignore, inspected below
        }
        try { p.WaitForExit(); } catch { }

        if (ct.IsCancellationRequested)
        {
            // 取消时也要把当前进程引用清掉，否则下次「取消」还可能去打一个已死的句柄
            lock (CurrentLock) { if (ReferenceEquals(_currentProcess, p)) _currentProcess = null; }
            throw new OperationCanceledException(ct);
        }

        string stdErr;
        lock (stderrLock) stdErr = string.Join("\n", stderrLines);
        onProgress?.Invoke(new ProgressInfo
        {
            Seconds = progress.Seconds,
            Duration = duration,
            Speed = progress.Speed,
            Fps = progress.Fps,
            Frame = progress.Frame,
            IsEnd = p.ExitCode == 0
        });
        lock (CurrentLock) { if (ReferenceEquals(_currentProcess, p)) _currentProcess = null; }
        return (p.ExitCode, stdErr);
    }

    private sealed class ProgressSnapshot
    {
        public double Duration;
        public long OutUs;
        public string OutTime;
        public double Speed;
        public double Fps;
        public int Frame;
        public double Seconds;

        public bool Feed(string line, out ProgressInfo info)
        {
            info = default;
            int eq = line.IndexOf('=');
            if (eq <= 0) return false;
            string key = line.Substring(0, eq).Trim();
            string val = line.Substring(eq + 1).Trim();
            switch (key)
            {
                case "frame":
                    int.TryParse(val, NumberStyles.Integer, Inv, out Frame);
                    return false;
                case "fps":
                    double.TryParse(val, NumberStyles.Float, Inv, out Fps);
                    return false;
                case "out_time_us":
                    if (long.TryParse(val, NumberStyles.Integer, Inv, out long us)) OutUs = us;
                    return false;
                case "out_time_ms":
                    if (OutUs <= 0 && long.TryParse(val, NumberStyles.Integer, Inv, out long ms)) OutUs = ms;
                    return false;
                case "out_time":
                    OutTime = val;
                    return false;
                case "speed":
                    if (val.EndsWith("x", StringComparison.OrdinalIgnoreCase)) val = val.Substring(0, val.Length - 1);
                    double.TryParse(val, NumberStyles.Float, Inv, out Speed);
                    return false;
                case "progress":
                {
                    double sec = OutUs / 1000000.0;
                    if (sec <= 0 && !string.IsNullOrEmpty(OutTime))
                    {
                        var parts = OutTime.Split(':');
                        if (parts.Length == 3 &&
                            double.TryParse(parts[0], NumberStyles.Float, Inv, out double hh) &&
                            double.TryParse(parts[1], NumberStyles.Float, Inv, out double mm) &&
                            double.TryParse(parts[2], NumberStyles.Float, Inv, out double ss))
                        {
                            sec = hh * 3600 + mm * 60 + ss;
                        }
                    }
                    if (sec > Seconds) Seconds = sec;
                    info = new ProgressInfo
                    {
                        Seconds = Seconds,
                        Duration = Duration,
                        Speed = Speed,
                        Fps = Fps,
                        Frame = Frame,
                        IsEnd = val == "end"
                    };
                    return true;
                }
            }
            return false;
        }
    }

    private static void WriteLastLog(string args, string stderr, string error)
    {
        try
        {
            string path = LastLogPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var sb = new StringBuilder();
            sb.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("命令: " + args);
            sb.AppendLine("结果: " + (error == null ? "成功" : "失败 - " + error));
            sb.AppendLine("---- stderr ----");
            sb.AppendLine(stderr);
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }
        catch { }
    }

    private static string Tail(string text, int lines)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var arr = text.Split('\n');
        int start = Math.Max(0, arr.Length - lines);
        return string.Join("\n", arr.Skip(start)).Trim();
    }

    private static void TryDelete(string path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }

    private static string Quote(string s) => "\"" + s.Replace("\"", "").TrimEnd('\\') + "\"";

    private static string FindFontFile()
    {
        string[] candidates =
        {
            // Windows
            @"C:\Windows\Fonts\msyh.ttc",
            @"C:\Windows\Fonts\msyhbd.ttc",
            @"C:\Windows\Fonts\simhei.ttf",
            @"C:\Windows\Fonts\simsun.ttc",
            @"C:\Windows\Fonts\arial.ttf",
            // macOS（系统自带中文字体）
            "/System/Library/Fonts/PingFang.ttc",
            "/System/Library/Fonts/STHeiti Medium.ttc",
            "/System/Library/Fonts/Hiragino Sans GB.ttc",
            "/System/Library/Fonts/Supplemental/Arial.ttf",
            "/Library/Fonts/Arial Unicode.ttf",
            // Linux（常见中文/通用字体）
            "/usr/share/fonts/opentype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/noto/NotoSansCJK-Regular.ttc",
            "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
            "/usr/share/fonts/truetype/wqy/wqy-microhei.ttc",
            "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf"
        };
        foreach (var c in candidates) { if (File.Exists(c)) return c; }
        // Unix 上再扫一遍常见字体目录，找任意一个能用的 ttf/ttc
        if (!IsWinHost)
        {
            foreach (var dir in new[] { "/usr/share/fonts", "/usr/local/share/fonts", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".fonts"), "/System/Library/Fonts" })
            {
                try
                {
                    if (!Directory.Exists(dir)) continue;
                    var hit = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
                        .FirstOrDefault(f =>
                        {
                            var e = Path.GetExtension(f).ToLowerInvariant();
                            return e == ".ttf" || e == ".ttc" || e == ".otf";
                        });
                    if (!string.IsNullOrEmpty(hit)) return hit;
                }
                catch { }
            }
        }
        return "";
    }

    // 滤镜参数里的文件路径：反斜杠/冒号/单引号转义后用单引号包住（drawtext 的 fontfile 要求）
    private static string EscFilterPath(string path)
        => "'" + path.Replace("\\", "\\\\").Replace(":", "\\:").Replace("'", "\\'") + "'";

    // drawtext 文本转义：冒号/反斜杠/单引号/百分号在滤镜参数里有特殊含义
    private static string EscDrawtext(string s)    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder();
        foreach (char ch in s)
        {
            switch (ch)
            {
                case '\\': sb.Append("\\\\"); break;
                case ':': sb.Append("\\:"); break;
                case '\'': sb.Append("\\'"); break;
                case '%': sb.Append("\\%"); break;
                // 逗号/分号/方括号在滤镜链里是分隔符，不转义会把整条链打断
                case ',': sb.Append("\\,"); break;
                case ';': sb.Append("\\;"); break;
                case '[': sb.Append("\\["); break;
                case ']': sb.Append("\\]"); break;
                // 回车换行会让 drawtext 的参数直接断开（整条滤镜链报错），压成空格
                case '\r':
                case '\n': sb.Append(' '); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    private static string Arg(string s)
    {
        if (s.IndexOfAny(new[] { ' ', '\t', '"' }) >= 0) return Quote(s);
        return s;
    }
}
