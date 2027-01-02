using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace VideoStudio;

/// <summary>
/// 跨平台界面：本机起一个 HTTP 服务，用浏览器当界面（macOS / Linux / Windows 通用）。
/// 处理逻辑全部复用 Windows 版同一份 FfmpegService，这里只负责收参数、报进度。
/// </summary>
internal sealed class WebServer
{
    private HttpListener _listener;
    private int _port;
    private volatile string _ffmpeg;
    private static string _uiCache;
    private bool _qsvProbed, _qsvValue;
    private const long MaxUploadBytes = 4L * 1024 * 1024 * 1024;

    // ---- 任务状态（单任务） ----
    private readonly object _lock = new();
    private string _state = "空闲";
    private double _ratio, _elapsed, _eta, _fps;
    private string _output = "";
    private long _seq;
    private readonly List<(long seq, string text)> _logs = new();
    private CancellationTokenSource _cts;
    private readonly Queue<string> _pendingLog = new();

    public string Url => $"http://127.0.0.1:{_port}/";

    public int Start()
    {
        _port = FindFreePort();
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _listener.Start();
        _ = Task.Run(LoopAsync);
        return _port;
    }

    private static int FindFreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private void SetState(string s)
    {
        lock (_lock) { _state = s; }
    }

    private void PushLog(string text)
    {
        lock (_lock)
        {
            _seq++;
            _logs.Add((_seq, text));
            while (_logs.Count > 400) _logs.RemoveAt(0);
        }
    }

    private async Task LoopAsync()
    {
        while (_listener.IsListening)
        {
            HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            string path = ctx.Request.Url?.AbsolutePath ?? "/";
            if (path == "/" || path == "/index.html")
            {
                WriteText(ctx, 200, "text/html; charset=utf-8", LoadUi());
                return;
            }
            if (path == "/api/status") { WriteJson(ctx, StatusJson()); return; }
            if (path == "/api/upload") { await UploadAsync(ctx); return; }
            if (path == "/api/probe") { await ProbeAsync(ctx); return; }
            if (path == "/api/start") { await StartJobAsync(ctx); return; }
            if (path == "/api/progress") { WriteJson(ctx, ProgressJson(ctx.Request.QueryString["since"])); return; }
            if (path == "/api/cancel") { Cancel(); WriteJson(ctx, Ok()); return; }
            if (path == "/api/open") { WriteJson(ctx, OpenFolder(ctx.Request.QueryString["path"]) ? Ok() : Err("文件夹不存在或打不开")); return; }
            WriteText(ctx, 404, "text/plain; charset=utf-8", "not found");
        }
        catch (Exception ex)
        {
            try { WriteJson(ctx, Err(ex.Message)); } catch { }
        }
    }

    private static string LoadUi()
    {
        if (_uiCache != null) return _uiCache;
        var asm = Assembly.GetExecutingAssembly();
        using var s = asm.GetManifestResourceStream("ui.html");
        if (s == null) return "<h1>界面资源缺失</h1>";
        using var r = new StreamReader(s, Encoding.UTF8);
        _uiCache = r.ReadToEnd();
        return _uiCache;
    }

    private static void WriteText(HttpListenerContext ctx, int code, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        try
        {
            ctx.Response.StatusCode = code;
            ctx.Response.ContentType = type;
            ctx.Response.ContentLength64 = bytes.Length;
            ctx.Response.OutputStream.Write(bytes, 0, bytes.Length);
        }
        finally
        {
            try { ctx.Response.OutputStream.Close(); } catch { }
        }
    }

    private static void WriteJson(HttpListenerContext ctx, object obj)
        => WriteText(ctx, 200, "application/json; charset=utf-8", JsonSerializer.Serialize(obj));

    private static object Ok() => new { ok = true };
    private static object Err(string msg) => new { ok = false, error = msg };

    private string GetFfmpeg()
    {
        string f = _ffmpeg;
        if (!string.IsNullOrEmpty(f) && File.Exists(f)) return f;
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(_ffmpeg) && File.Exists(_ffmpeg)) return _ffmpeg;
            _ffmpeg = FfmpegService.EnsureFfmpeg();
            return _ffmpeg;
        }
    }

    private object StatusJson()
    {
        try { _ffmpeg = GetFfmpeg(); } catch { _ffmpeg = null; }
        string os = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsMacOS() ? "macOS" : "Linux";
        return new
        {
            ok = true,
            version = AppVersion.Text,
            os,
            engine = !string.IsNullOrEmpty(_ffmpeg) && File.Exists(_ffmpeg),
            enginePath = _ffmpeg
        };
    }

    // ---- 上传：浏览器把文件 POST 过来，落到本机临时目录 ----
    private async Task UploadAsync(HttpListenerContext ctx)
    {
        if (ctx.Request.ContentLength64 > MaxUploadBytes)
        {
            WriteJson(ctx, Err("文件太大，超过 4GB 上限"));
            return;
        }
        string name = ctx.Request.QueryString["name"];
        if (string.IsNullOrWhiteSpace(name)) name = "input.mp4";
        name = Path.GetFileName(name);
        if (name.Length > 120) name = name.Substring(name.Length - 120);
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio", "uploads");
        Directory.CreateDirectory(dir);
        string safeName = string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "input.mp4";
        string target = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}_{Guid.NewGuid().ToString("N").Substring(0, 4)}_{safeName}");
        try
        {
            long total = 0;
            await using (var fs = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                var buf = new byte[1 << 20];
                int n;
                while ((n = await ctx.Request.InputStream.ReadAsync(buf, 0, buf.Length)) > 0)
                {
                    total += n;
                    if (total > MaxUploadBytes)
                    {
                        fs.Close();
                        try { File.Delete(target); } catch { }
                        WriteJson(ctx, Err("文件太大，超过 4GB 上限"));
                        return;
                    }
                    await fs.WriteAsync(buf, 0, n);
                }
            }
            WriteJson(ctx, new { ok = true, path = target, name = safeName });
        }
        catch
        {
            try { if (File.Exists(target)) File.Delete(target); } catch { }
            throw;
        }
    }

    private async Task ProbeAsync(HttpListenerContext ctx)
    {
        string path = ctx.Request.QueryString["path"];
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) { WriteJson(ctx, Err("文件不存在")); return; }
        string ff = GetFfmpeg();
        var info = await FfmpegService.ProbeAsync(ff, path);
        WriteJson(ctx, new
        {
            ok = true,
            info = new
            {
                width = info.Width, height = info.Height, fps = info.Fps,
                duration = info.Duration, codec = info.Codec,
                hasAudio = info.HasAudio, sizeBytes = info.SizeBytes
            }
        });
    }

    private void Cancel()
    {
        try { _cts?.Cancel(); } catch { }
    }

    private async Task StartJobAsync(HttpListenerContext ctx)
    {
        bool busy;
        lock (_lock)
        {
            busy = _state == "运行中" || _state == "准备中";
            if (!busy) _state = "准备中";
        }
        if (busy)
        {
            // 网络响应放在锁外，避免慢客户端把整个服务卡住
            WriteJson(ctx, Err("已经有一个任务在跑"));
            return;
        }
        try
        {
            await StartJobCoreAsync(ctx);
        }
        catch
        {
            lock (_lock) { if (_state == "准备中") _state = "空闲"; }
            throw;
        }
    }

    private void FailStart(HttpListenerContext ctx, string msg)
    {
        lock (_lock) { if (_state == "准备中") _state = "空闲"; }
        WriteJson(ctx, Err(msg));
    }

    private async Task StartJobCoreAsync(HttpListenerContext ctx)
    {
        string body;
        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
            body = await r.ReadToEndAsync();
        if (string.IsNullOrWhiteSpace(body)) { FailStart(ctx, "请求内容为空"); return; }

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        string input = Str(root, "path");
        if (string.IsNullOrWhiteSpace(input) || !File.Exists(input)) { FailStart(ctx, "源文件不见了"); return; }

        string ff = GetFfmpeg();
        var info = await FfmpegService.ProbeAsync(ff, input);

        var o = new ProcessOptions { InputPath = input, Info = info };

        int blur = Num(root, "blur", 1);
        o.Blur = blur == 0 ? BlurMode.Off : (blur == 2 ? BlurMode.Directional : BlurMode.Temporal);
        o.BlurStrength = Num(root, "blurStrength", 60);
        o.BlurAngle = Num(root, "blurAngle", 0);

        string scale = Str(root, "scale");
        o.Upscale = scale != "off";
        if (scale == "2k") { o.TargetWidth = 2560; o.TargetHeight = 1440; }
        else if (scale == "1080") { o.TargetWidth = 1920; o.TargetHeight = 1080; }
        else { o.TargetWidth = 3840; o.TargetHeight = 2160; }
        o.Sharpness = Num(root, "sharp", 55);

        o.FpsEnabled = Bool(root, "fpsOn");
        o.TargetFps = Num(root, "fps", 120);
        int fpsq = Num(root, "fpsq", 0);
        o.FpsQuality = fpsq == 1 ? FpsQuality.High : (fpsq == 2 ? FpsQuality.Standard : FpsQuality.Blend);

        o.Grayscale = Bool(root, "gray");
        o.Codec = Num(root, "codec", 0) == 1 ? EncodeCodec.HEVC : EncodeCodec.H264;
        o.Accel = Num(root, "accel", 0) == 1 ? AccelMode.Cpu : AccelMode.Auto;
        int q = Num(root, "quality", 0);
        o.Quality = q == 1 ? QualityPreset.Balanced : (q == 2 ? QualityPreset.Ultra : QualityPreset.High);
        int hdr = Num(root, "hdr", 0);
        o.Hdr = hdr == 1 ? HdrMode.Look : (hdr == 2 ? HdrMode.LookPlus : (hdr == 3 ? HdrMode.Hdr10 : HdrMode.Off));
        int mbps = Num(root, "bitrate", 0);
        o.VideoBitrateKbps = mbps > 0 ? mbps * 1000 : 0;

        int fmt = Num(root, "format", 0);
        o.OutputFormat = fmt switch
        {
            1 => OutFormat.Mkv, 2 => OutFormat.Mov, 3 => OutFormat.Webm,
            4 => OutFormat.Gif, 5 => OutFormat.Mp3, 6 => OutFormat.Avi, _ => OutFormat.Mp4
        };

        int audio = Num(root, "audio", 0);
        o.Audio = (AudioMode)Math.Clamp(audio, 0, 6);
        o.AudioVolume = Num(root, "vol", 50);
        o.AudioPreset = Num(root, "audioPreset", 0);

        if (Num(root, "rangeMode", 0) == 1) o.LimitSeconds = Num(root, "rangeSec", 3);
        int speed = Num(root, "speed", 100);
        o.Speed = Math.Clamp(speed / 100.0, 0.5, 2.0);
        o.Rotation = Num(root, "rotation", 0);
        o.FlipH = Bool(root, "flipH");
        o.SubtitleText = Str(root, "subtitle");
        o.SubtitlePos = Num(root, "subPos", 3);

        string outDir = Str(root, "outDir");
        o.OutputDirectory = string.IsNullOrWhiteSpace(outDir) ? null : outDir;
        string outName = Str(root, "outName");
        o.OutputPath = string.IsNullOrWhiteSpace(outName)
            ? FfmpegService.BuildOutputPath(o)
            : Path.Combine(string.IsNullOrWhiteSpace(outDir) ? (Path.GetDirectoryName(input) ?? ".") : outDir, outName);

        bool qsv = false;
        if (o.Accel != AccelMode.Cpu)
        {
            bool probed;
            lock (_lock) { probed = _qsvProbed; qsv = _qsvValue; }
            if (!probed)
            {
                try { qsv = await FfmpegService.ProbeQsvAsync(ff); } catch { qsv = false; }
                lock (_lock) { _qsvProbed = true; _qsvValue = qsv; }
            }
        }

        var newCts = new CancellationTokenSource();
        CancellationTokenSource oldCts;
        lock (_lock)
        {
            oldCts = _cts;
            _cts = newCts;
            _state = "运行中"; _ratio = 0; _elapsed = 0; _eta = 0; _fps = 0; _output = "";
            _logs.Clear();
            // _seq 保持全局递增，不归零，避免前端 since 游标和上一轮撞车
        }
        try { oldCts?.Dispose(); } catch { }

        var ct = newCts.Token;
        _ = Task.Run(async () =>
        {
            var sw = Stopwatch.StartNew();
            DateTime last = DateTime.MinValue;
            try
            {
                var result = await FfmpegService.RunAsync(ff, o, qsv,
                    p =>
                    {
                        lock (_lock)
                        {
                            _ratio = p.Duration > 0.05 ? Math.Clamp(p.Seconds / p.Duration, 0, 1) : 0;
                            _elapsed = sw.Elapsed.TotalSeconds;
                            _fps = p.Fps;
                            double remain = p.Duration - p.Seconds;
                            if (p.Speed > 0.02 && remain > 0) _eta = remain / p.Speed;
                            else if (_ratio > 0.02) _eta = sw.Elapsed.TotalSeconds * (1 - _ratio) / _ratio;
                        }
                    },
                    s =>
                    {
                        if ((DateTime.Now - last).TotalMilliseconds < 250) return;
                        last = DateTime.Now;
                        PushLog(s);
                    },
                    ct);

                lock (_lock)
                {
                    _ratio = 1; _elapsed = sw.Elapsed.TotalSeconds; _eta = 0;
                    _state = "完成";
                    _output = result.OutputPath;
                }
                PushLog($"完成，用时 {sw.Elapsed.TotalSeconds:0.0} 秒：{result.OutputPath}");
            }
            catch (OperationCanceledException)
            {
                lock (_lock) { _state = "已取消"; _eta = 0; }
                PushLog("任务已取消");
            }
            catch (Exception ex)
            {
                lock (_lock) { _state = "失败"; _eta = 0; }
                PushLog("出错：" + ex.Message);
            }
        });

        WriteJson(ctx, new { ok = true, output = o.OutputPath });
    }

    private object ProgressJson(string sinceRaw)
    {
        long since = 0;
        long.TryParse(sinceRaw, out since);
        lock (_lock)
        {
            var newLogs = _logs.Where(l => l.seq > since).Select(l => new { seq = l.seq, text = l.text }).ToList();
            return new
            {
                ok = true,
                progress = new
                {
                    state = _state,
                    ratio = _ratio,
                    elapsed = _elapsed,
                    eta = _eta,
                    fps = _fps,
                    output = _output,
                    seq = _seq,
                    logs = newLogs.Select(l => l.text)
                }
            };
        }
    }

    private bool OpenFolder(string target)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(target)) return false;
            string dir = Path.GetFullPath(target);
            if (File.Exists(dir)) dir = Path.GetDirectoryName(dir);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return false;
            // 只允许打开用户目录/临时目录/挂载盘里的普通文件夹，不打开磁盘根目录
            if (string.Equals(dir.TrimEnd(Path.DirectorySeparatorChar), Path.GetPathRoot(dir).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                return false;
            var psi = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            if (OperatingSystem.IsWindows())
            {
                psi.FileName = "explorer.exe";
                psi.Arguments = "\"" + dir.Replace("\"", "") + "\"";
            }
            else if (OperatingSystem.IsMacOS()) { psi.FileName = "open"; psi.ArgumentList.Add(dir); }
            else { psi.FileName = "xdg-open"; psi.ArgumentList.Add(dir); }
            using var p = Process.Start(psi);
            return p != null;
        }
        catch { return false; }
    }

    private static string Str(JsonElement root, string key, string def = "")
        => root.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString() ?? def) : def;

    private static int Num(JsonElement root, string key, int def)
    {
        if (!root.TryGetProperty(key, out var v)) return def;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i)) return i;
        if (v.ValueKind == JsonValueKind.String && int.TryParse(v.GetString(), out int j)) return j;
        return def;
    }

    private static bool Bool(JsonElement root, string key, bool def = false)
    {
        if (!root.TryGetProperty(key, out var v)) return def;
        if (v.ValueKind == JsonValueKind.True) return true;
        if (v.ValueKind == JsonValueKind.False) return false;
        if (v.ValueKind == JsonValueKind.String) return v.GetString() == "1" || v.GetString() == "true";
        return def;
    }
}
