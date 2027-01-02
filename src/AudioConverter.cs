using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace VideoStudio;

/// <summary>音频格式转换：把音频文件（或视频里的声音）转成常见的 MP3 / WAV / FLAC / M4A / OGG。</summary>
public static class AudioConverter
{
    public static readonly string[] Exts = { "mp3", "wav", "flac", "m4a", "ogg" };

    public static readonly string[] Labels =
    {
        "MP3 · 哪都能播",
        "WAV · 不压缩（文件大）",
        "FLAC · 无损、省点空间",
        "M4A · 苹果/手机常用",
        "OGG · 游戏网页常用"
    };

    public static readonly string[] QualityLabels =
    {
        "轻巧 · 文件小",
        "标准 · 推荐",
        "高音质 · 最清楚"
    };

    public static int FormatIndex(string name)
    {
        string n = (name ?? "").Trim().TrimStart('.').ToLowerInvariant();
        if (n == "aac") n = "m4a";
        for (int i = 0; i < Exts.Length; i++)
            if (Exts[i] == n) return i;
        return -1;
    }

    public static string Extension(int fmtIdx)
        => fmtIdx >= 0 && fmtIdx < Exts.Length ? Exts[fmtIdx] : "mp3";

    public static bool IsLossless(int fmtIdx) => fmtIdx == 1 || fmtIdx == 2; // WAV / FLAC

    private static string Quote(string p) => "\"" + (p ?? "").Replace("\"", "\\\"") + "\"";

    public static string BuildArguments(string input, string output, int fmtIdx, int qualityIdx)
    {
        qualityIdx = Math.Clamp(qualityIdx, 0, 2);
        var sb = new StringBuilder();
        sb.Append("-hide_banner -nostdin -y -progress pipe:1 -nostats -i ").Append(Quote(input));
        // 只取第一条声音，丢掉视频画面；保留原文件的标题/歌手等信息
        sb.Append(" -vn -map 0:a:0 -map_metadata 0");
        switch (fmtIdx)
        {
            case 1: // WAV
                sb.Append(" -c:a pcm_s16le");
                break;
            case 2: // FLAC
                sb.Append(" -c:a flac -compression_level 5");
                break;
            case 3: // M4A (AAC)
                sb.Append(" -c:a aac -b:a ").Append(qualityIdx == 0 ? "128k" : qualityIdx == 1 ? "192k" : "256k");
                sb.Append(" -movflags +faststart");
                break;
            case 4: // OGG
                sb.Append(" -c:a libvorbis -q:a ").Append(qualityIdx == 0 ? "4" : qualityIdx == 1 ? "6" : "8");
                break;
            default: // MP3
                sb.Append(" -c:a libmp3lame -b:a ").Append(qualityIdx == 0 ? "128k" : qualityIdx == 1 ? "192k" : "320k");
                sb.Append(" -id3v2_version 3");
                break;
        }
        sb.Append(' ').Append(Quote(output));
        return sb.ToString();
    }

    /// <summary>把任意音频/视频文件的声音转成指定格式。返回输出路径。</summary>
    public static async Task<string> ConvertAsync(string ffmpeg, string input, string output, int fmtIdx, int qualityIdx,
        Action<string> onLog, Action<double> onProgress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ffmpeg) || !File.Exists(ffmpeg))
            throw new InvalidOperationException("找不到处理引擎 ffmpeg，请重新打开程序再试。");
        if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
            throw new InvalidOperationException("找不到要转换的文件，请重新选择。");
        string outDir = Path.GetDirectoryName(output);
        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
        TryDelete(output);

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            Arguments = BuildArguments(input, output, fmtIdx, qualityIdx),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        onLog?.Invoke("audio-convert: " + Path.GetFileName(input) + " -> " + Path.GetFileName(output));
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动转换程序。");

        double duration = 0;
        var errLines = new List<string>();
        p.ErrorDataReceived += (s, e) =>
        {
            if (e.Data == null) return;
            lock (errLines)
            {
                errLines.Add(e.Data);
                if (errLines.Count > 120) errLines.RemoveAt(0);
                if (duration <= 0) duration = ParseDuration(e.Data);
            }
        };
        p.BeginErrorReadLine();

        try
        {
            string line;
            while ((line = await p.StandardOutput.ReadLineAsync()) != null)
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal))
                {
                    if (long.TryParse(line.Substring(12).Trim(), out long us) && us > 0 && duration > 0)
                        onProgress?.Invoke(Math.Clamp(us / 1_000_000.0 / duration, 0, 1));
                }
                else if (line.StartsWith("progress=", StringComparison.Ordinal) && line.Contains("end"))
                {
                    onProgress?.Invoke(1);
                }
            }
            await p.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            try { if (!p.HasExited) p.Kill(true); } catch { }
            TryDelete(output);
            throw;
        }

        if (p.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length < 512)
        {
            TryDelete(output);
            string body;
            lock (errLines) body = string.Join("\n", errLines);
            throw new InvalidOperationException(FriendlyError(body));
        }
        onProgress?.Invoke(1);
        return output;
    }

    private static double ParseDuration(string line)
    {
        int i = line.IndexOf("Duration:", StringComparison.Ordinal);
        if (i < 0) return 0;
        string s = line.Substring(i + 9).Trim();
        int comma = s.IndexOf(',');
        if (comma > 0) s = s.Substring(0, comma).Trim();
        var parts = s.Split(':');
        if (parts.Length != 3) return 0;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double h)) return 0;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double m)) return 0;
        if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double sec)) return 0;
        return h * 3600 + m * 60 + sec;
    }

    private static string FriendlyError(string err)
    {
        string low = (err ?? "").ToLowerInvariant();
        if (low.Contains("matches no streams") || low.Contains("does not contain any stream") ||
            low.Contains("output file does not contain any stream") || low.Contains("stream map"))
            return "这个文件里没有声音（或者声音读不出来），换一个带声音的文件试试。";
        if (low.Contains("invalid data found") || low.Contains("moov atom not found"))
            return "这个文件打不开，可能不是音频/视频文件，或者文件坏了。";
        string[] lines = (err ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        string tail = string.Join("；", lines.Skip(Math.Max(0, lines.Length - 3)).Select(x => x.Trim()));
        if (tail.Length > 240) tail = tail.Substring(0, 240) + "…";
        return "转换失败：" + (tail.Length > 0 ? tail : "未知错误");
    }

    private static void TryDelete(string path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }
}
