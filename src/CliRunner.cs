using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace VideoStudio;

internal static class CliRunner
{
    public static async Task<int> RunAsync(string[] args)
    {
        var a = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            string key = args[i].Substring(2);
            if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
            {
                a[key] = args[++i];
            }
            else
            {
                a[key] = "1";
            }
        }

        string logPath = a.TryGetValue("log", out var lp) ? lp : Path.Combine(Path.GetTempPath(), "videostudio_cli.log");
        var log = new List<string>();
        var sw = Stopwatch.StartNew();

        void L(string s)
        {
            lock (log)
            {
                log.Add($"[{sw.Elapsed.TotalSeconds:0.0}s] {s}");
                try { File.WriteAllLines(logPath, log, new UTF8Encoding(false)); } catch { }
            }
        }

        try
        {
            if (!a.TryGetValue("input", out var input)) throw new ArgumentException("missing --input");
            string outDir = a.TryGetValue("out", out var od) ? od : (Path.GetDirectoryName(input) ?? ".");
            string ff = FfmpegService.EnsureFfmpeg();
            L("ffmpeg=" + ff);

            if (a.TryGetValue("audio-format", out var afmt))
            {
                int fmtIdx = AudioConverter.FormatIndex(afmt);
                if (fmtIdx < 0) throw new ArgumentException("unknown --audio-format: " + afmt);
                string qn = a.TryGetValue("audio-quality", out var aq) ? aq.ToLowerInvariant() : "std";
                int qi = qn == "small" ? 0 : (qn == "high" ? 2 : 1);
                string ext = AudioConverter.Extension(fmtIdx);
                string outName = a.TryGetValue("name", out var an0) && !string.IsNullOrWhiteSpace(an0)
                    ? an0 : Path.GetFileNameWithoutExtension(input) + "." + ext;
                if (!string.Equals(Path.GetExtension(outName), "." + ext, StringComparison.OrdinalIgnoreCase))
                    outName = Path.ChangeExtension(outName, "." + ext);
                string outPath = Path.Combine(outDir, outName);
                L("output=" + outPath);
                var ap = await AudioConverter.ConvertAsync(ff, input, outPath, fmtIdx, qi, s => L("log: " + s), null, CancellationToken.None);
                var afi = new FileInfo(ap);
                L($"OK elapsed={sw.Elapsed.TotalSeconds:0.0}s size={afi.Length} path={ap}");
                return 0;
            }

            bool qsv = false;
            if (!a.TryGetValue("accel", out var accel) || !accel.Equals("cpu", StringComparison.OrdinalIgnoreCase))
            {
                qsv = await FfmpegService.ProbeQsvAsync(ff);
                L("qsv=" + qsv);
            }

            var info = await FfmpegService.ProbeAsync(ff, input);
            L($"probe: {info.Width}x{info.Height} {info.Fps.ToString("0.###", CultureInfo.InvariantCulture)}fps {info.Duration.ToString("0.###", CultureInfo.InvariantCulture)}s {info.Codec} audio={info.HasAudio} size={info.SizeBytes}");

            var o = new ProcessOptions
            {
                InputPath = input,
                Info = info,
                OutputDirectory = outDir
            };

            string blur = a.TryGetValue("blur", out var bv) ? bv.ToLowerInvariant() : "temporal";
            o.Blur = blur == "off" ? BlurMode.Off : (blur == "direction" ? BlurMode.Directional : BlurMode.Temporal);
            if (a.TryGetValue("strength", out var st)) o.BlurStrength = int.Parse(st, CultureInfo.InvariantCulture);
            if (a.TryGetValue("angle", out var ang)) o.BlurAngle = int.Parse(ang, CultureInfo.InvariantCulture);

            string scale = a.TryGetValue("scale", out var sc) ? sc.ToLowerInvariant() : "4k";
            o.Upscale = scale != "off";
            if (scale == "2k") { o.TargetWidth = 2560; o.TargetHeight = 1440; }
            else if (scale == "1080") { o.TargetWidth = 1920; o.TargetHeight = 1080; }
            else { o.TargetWidth = 3840; o.TargetHeight = 2160; }
            if (a.TryGetValue("sharp", out var sh)) o.Sharpness = int.Parse(sh, CultureInfo.InvariantCulture);

            string fps = a.TryGetValue("fps", out var fv) ? fv.ToLowerInvariant() : "120";
            if (fps == "off") o.FpsEnabled = false;
            else
            {
                o.FpsEnabled = true;
                o.TargetFps = int.Parse(fps, CultureInfo.InvariantCulture);
            }
            string fpsq = a.TryGetValue("fpsq", out var fq) ? fq.ToLowerInvariant() : "std";
            o.FpsQuality = fpsq == "high" ? FpsQuality.High : (fpsq == "blend" ? FpsQuality.Blend : FpsQuality.Standard);

            // 黑白：--gray on/off（兼容旧写法）；--graystyle 1~5 直接指定档位
            // 1=自然 2=高级灰 3=硬朗 4=浓郁 5=胶片 6=暖调
            if (a.TryGetValue("gray", out var gv))
            {
                string g = gv.ToLowerInvariant();
                o.Grayscale = g == "on" || g == "1" || g == "true" || g == "yes";
            }
            if (a.TryGetValue("graystyle", out var gs) &&
                int.TryParse(gs, NumberStyles.Integer, CultureInfo.InvariantCulture, out int gsi) && gsi >= 0 && gsi <= 6)
            {
                o.GrayStyle = (GrayStyle)gsi;
            }

            o.Codec = a.TryGetValue("codec", out var cv) && cv.Equals("h265", StringComparison.OrdinalIgnoreCase) ? EncodeCodec.HEVC : EncodeCodec.H264;
            o.Accel = a.TryGetValue("accel", out var av) && av.Equals("cpu", StringComparison.OrdinalIgnoreCase) ? AccelMode.Cpu : AccelMode.Auto;
            string quality = a.TryGetValue("quality", out var qv) ? qv.ToLowerInvariant() : "high";
            o.Quality = quality == "balanced" ? QualityPreset.Balanced : (quality == "ultra" ? QualityPreset.Ultra : QualityPreset.High);
            string hdr = a.TryGetValue("hdr", out var hv) ? hv.ToLowerInvariant() : "off";
            o.Hdr = hdr == "look" ? HdrMode.Look : (hdr == "lookplus" ? HdrMode.LookPlus : (hdr == "hdr10" ? HdrMode.Hdr10 : HdrMode.Off));
            if (a.TryGetValue("bitrate", out var br) && double.TryParse(br, NumberStyles.Float, CultureInfo.InvariantCulture, out double mbps) && mbps > 0)
            {
                o.VideoBitrateKbps = (int)Math.Round(mbps * 1000.0);
            }
            if (a.TryGetValue("audio", out var au))
            {
                string mode = au.ToLowerInvariant();
                o.Audio = (mode == "dolby" || mode == "dolby51" || mode == "eac3") ? AudioMode.Dolby51
                    : (mode == "lossless192" || mode == "alac192") ? AudioMode.Lossless192
                    : ((mode == "lossless" || mode == "alac") ? AudioMode.Lossless
                    : ((mode == "on" || mode == "enhance" || mode == "aac") ? AudioMode.Enhance
                    : ((mode == "mastering" || mode == "master") ? AudioMode.Mastering
                    : ((mode == "manual") ? AudioMode.Manual : AudioMode.Off))));
            }

            if (a.TryGetValue("range", out var rv) && double.TryParse(rv, NumberStyles.Float, CultureInfo.InvariantCulture, out double range))
            {
                o.LimitSeconds = range;
            }
            if (a.TryGetValue("clips", out var clipsArg))
            {
                foreach (var part in clipsArg.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var ab = part.Split('-');
                    if (ab.Length != 2) continue;
                    if (double.TryParse(ab[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double cs) &&
                        double.TryParse(ab[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ce))
                        o.Clips.Add(new ClipSegment { Start = cs, End = ce });
                }
            }
            if (a.TryGetValue("name", out var nm)) o.OutputPath = Path.Combine(outDir, nm);
            if (string.IsNullOrEmpty(o.OutputPath)) o.OutputPath = FfmpegService.BuildOutputPath(o);
            L("output=" + o.OutputPath);

            DateTime last = DateTime.MinValue;
            var result = await FfmpegService.RunAsync(ff, o, qsv,
                p =>
                {
                    if ((DateTime.Now - last).TotalMilliseconds > 1500)
                    {
                        last = DateTime.Now;
                        L($"progress: {p.Seconds:0.0}/{p.Duration:0.0}s speed={p.Speed:0.00} fps={p.Fps:0.0} frame={p.Frame}");
                    }
                },
                s => L("log: " + s),
                CancellationToken.None);
            var fi = new FileInfo(result.OutputPath);
            L($"OK usedQsv={result.UsedQsv} retriedCpu={result.RetriedCpu} elapsed={result.Elapsed.TotalSeconds:0.0}s size={fi.Length} path={result.OutputPath}");
            return 0;
        }
        catch (Exception ex)
        {
            L("ERR " + ex.Message);
            return 1;
        }
    }
}