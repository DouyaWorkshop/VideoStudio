using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoStudio;

/// <summary>更新源类型。</summary>
public enum UpdateKind { None = 0, GitHub = 1, Gitee = 2 }

public sealed class UpdateInfo
{
    public string Tag = "";
    public string Notes = "";
    public string AssetName = "";
    public string AssetUrl = "";
    public long Size;
    public string HtmlUrl = "";
    /// <summary>两位小数版本号整数：v1.43 → 143</summary>
    public int Version;
    /// <summary>资产是安装包（跑静默安装）还是裸 exe（直接覆盖自身）。</summary>
    public bool IsInstaller;
    /// <summary>便携更新包：免安装版下载它，解出新 exe 后覆盖自身，保持免安装形态。</summary>
    public bool IsPortable;
    /// <summary>GitHub 给的 sha256 摘要（形如 "sha256:abcd..."），用于下载后校验。</summary>
    public string Digest = "";
    /// <summary>增量补丁包（只含改动的文件），有就用它，下载小、替换快。</summary>
    public string PatchName = "";
    public string PatchUrl = "";
    public long PatchSize;
    public string PatchSha256 = "";
}

/// <summary>
/// 基于 GitHub / Gitee Releases 的自动更新：查最新版本 → 下载 → 覆盖 exe 重启 或 静默安装。
/// 仓库格式 "owner/repo"。
/// </summary>
public static class Updater
{
    /// <summary>默认设置（第一次运行没配置时就用这些）。</summary>
    public static UpdateKind Kind = UpdateKind.Gitee;
    public static string Repo = "liyuanzhi520/VideoStudio";
    /// <summary>GitHub 备用接力仓库（Gitee 连不上时自动从这里找新版；旧号 XiaodouyaLab 已被封，换新号 DouyaWorkshop）。</summary>
    public const string GitHubRepo = "DouyaWorkshop/VideoStudio";
    /// <summary>手动下载页（蓝奏云备用文件夹），两个自动源都失败时打开它手动下。</summary>
    public static string DownloadPage = "https://78916767.lanzout.com/b01i67vcqd";

    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static string KindName => Kind switch
    {
        UpdateKind.GitHub => "GitHub",
        UpdateKind.Gitee => "Gitee",
        _ => "未启用"
    };

    /// <summary>"v1.43" / "1.43" / "release-1.43" → 143</summary>
    public static int ParseVersion(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var m = Regex.Match(text, @"(\d+)\s*[._]\s*(\d+)");
        if (!m.Success)
        {
            var m2 = Regex.Match(text, @"^\D*(\d+)");
            if (!m2.Success) return 0;
            // 超长数字直接当无效，避免溢出把程序搞崩
            return int.TryParse(m2.Groups[1].Value, out int v1) && v1 > 0 && v1 <= 9999 ? v1 * 100 : 0;
        }
        if (!int.TryParse(m.Groups[1].Value, out int major) || major > 9999) return 0;
        string minor = m.Groups[2].Value;
        if (minor.Length == 1) minor += "0";
        if (minor.Length > 2) minor = minor.Substring(0, 2);
        return int.TryParse(minor, out int mn) ? major * 100 + mn : 0;
    }

    /// <summary>
    /// Gitee 专用快通道：读仓库根目录的 latest.txt（普通文件，不走 API，不受 API 频率限制）。
    /// 文件格式，一行一个版本，`#` 开头当更新说明：
    ///   1.93|VideoStudio_Setup_1.93.exe|https://gitee.com/owner/repo/releases/download/v1.93/VideoStudio_Setup_1.93.exe
    /// handled=true 表示这份文件读到了并已作出判断（可能返回 null 表示已是最新）。
    /// </summary>
    private static async Task<(bool handled, UpdateInfo info)> CheckViaPlainFileAsync(
        string repo, string currentVersion, CancellationToken ct)
    {
        try
        {
            string url = "https://gitee.com/" + repo + "/raw/master/latest.txt?t=" + DateTime.Now.Ticks;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var resp = await Http.GetAsync(url, cts.Token);
            if (!resp.IsSuccessStatusCode) return (false, null);
            string txt = await resp.Content.ReadAsStringAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(txt) || txt.TrimStart().StartsWith("<")) return (false, null); // 拿到的是网页 → 当没读到

            var notes = new StringBuilder();
            int patchVer = 0, patchSize = 0;
            string patchName = "", patchUrl = "", patchSha = "";
            var dataLines = new List<string>();
            foreach (var raw in txt.Split('\n'))
            {
                string line = raw.Trim().TrimEnd('\r');
                if (line.Length == 0) continue;
                if (line.StartsWith("#"))
                {
                    notes.AppendLine(line.Substring(1).Trim());
                    continue;
                }
                var pp = line.Split('|');
                // 增量更新已撤掉（老是失败）：latest.txt 里的 patch 行直接忽略，一律走完整安装包
                if (pp[0].Trim().Equals("patch", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                dataLines.Add(line);
            }
            foreach (var line in dataLines)
            {
                var parts = line.Split('|');
                if (parts.Length < 3) continue;
                int ver = ParseVersion(parts[0]);
                if (ver <= 0) continue;

                if (ver <= ParseVersion(currentVersion)) return (true, null);   // 已经是最新

                var info = new UpdateInfo
                {
                    Tag = "v" + (ver / 100) + "." + (ver % 100).ToString("00"),
                    Version = ver,
                    AssetName = parts[1].Trim(),
                    AssetUrl = parts[2].Trim(),
                    HtmlUrl = DownloadPage,
                    Notes = notes.ToString().Trim()
                };
                string nm = info.AssetName.ToLowerInvariant();
                info.IsInstaller = nm.Contains("setup") || nm.Contains("install") || nm.Contains("安装包");
                info.IsPortable = !info.IsInstaller && nm.Contains("portable");
                if (patchVer == ver && patchUrl.Length > 0)
                {
                    info.PatchName = patchName;
                    info.PatchUrl = patchUrl;
                    info.PatchSize = patchSize;
                    info.PatchSha256 = patchSha.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? patchSha.Substring(7) : patchSha;
                }
                return (true, info);
            }
            return (false, null);   // 文件在但没解析出有效行 → 退回 API
        }
        catch { return (false, null); }
    }

    /// <summary>
    /// 查最新 Release；本地已是最新（或没有更新）返回 null。
    /// 自动更新统一走 Gitee（主渠道）；GitHub 只作源码备份、不发布新版安装包，不再作为自动更新备用源，
    /// 避免 Gitee 连不上时从 GitHub 拿到旧版本或误报已是最新。Gitee 失败时让用户改用蓝奏云手动下载。
    /// </summary>
    public static async Task<UpdateInfo> CheckAsync(string currentVersion, CancellationToken ct)
    {
        if (Kind == UpdateKind.None)
            throw new InvalidOperationException("还没有启用自动更新（当前设为「关闭」）。");

        try
        {
            return await CheckGiteeAsync(Repo.Trim().Trim('/'), currentVersion, ct);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("自动更新没连上 Gitee：" + ex.Message + "。可以稍后再试，或点「手动下载页」从蓝奏云下载新版。");
        }
    }

    /// <summary>只查 Gitee：先读普通文件 latest.txt（不走 API、不限流），读不到再退回 Gitee API。</summary>
    private static async Task<UpdateInfo> CheckGiteeAsync(string repo, string currentVersion, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new InvalidOperationException("还没填 Gitee 仓库（owner/repo）。");

        var (handled, fast) = await CheckViaPlainFileAsync(repo, currentVersion, ct);
        if (handled) return fast;

        string url = "https://gitee.com/api/v5/repos/" + repo + "/releases/latest";
        string body = await GetReleaseJsonAsync(url, ct);
        return ParseReleaseJson(body, currentVersion);
    }

    /// <summary>只查 GitHub：走 latest Release 接口。</summary>
    private static async Task<UpdateInfo> CheckGitHubAsync(string repo, string currentVersion, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(repo))
            throw new InvalidOperationException("还没填 GitHub 仓库（owner/repo）。");

        string url = "https://api.github.com/repos/" + repo + "/releases/latest";
        string body = await GetReleaseJsonAsync(url, ct);
        return ParseReleaseJson(body, currentVersion);
    }

    /// <summary>GET 一个 Release 接口，按状态码翻成中文提示，返回正文 JSON。</summary>
    private static async Task<string> GetReleaseJsonAsync(string url, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", "VideoStudio-Updater");
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token);
        string body = await resp.Content.ReadAsStringAsync(cts.Token);
        if (!resp.IsSuccessStatusCode)
        {
            if ((int)resp.StatusCode == 404)
                throw new InvalidOperationException("仓库或 Release 不存在（404）。");
            if ((int)resp.StatusCode == 403 || (int)resp.StatusCode == 429)
                throw new InvalidOperationException("更新服务器忙（请求太频繁被限流），等几分钟再点「检查更新」就行。");
            throw new InvalidOperationException($"更新服务器返回 {(int)resp.StatusCode}：{Truncate(body, 120)}");
        }
        return body;
    }

    /// <summary>解析 Release 接口返回的 JSON，挑出适配当前形态（安装包/便携包）的 exe 资产。</summary>
    private static UpdateInfo ParseReleaseJson(string body, string currentVersion)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        var info = new UpdateInfo();
        if (root.TryGetProperty("tag_name", out var tag)) info.Tag = tag.GetString() ?? "";
        if (root.TryGetProperty("body", out var note)) info.Notes = note.GetString() ?? "";
        if (root.TryGetProperty("html_url", out var html)) info.HtmlUrl = html.GetString() ?? "";
        info.Version = ParseVersion(info.Tag);
        if (info.Version <= ParseVersion(currentVersion)) return null;

        if (root.TryGetProperty("assets", out var assets))
        {
            // 先搞清楚自己是什么形态：
            //   安装版（从安装目录启动）→ 优先挑安装包，走静默安装
            //   免安装版（exe 自己放着跑）→ 优先挑便携包，解出新 exe 覆盖自身，路径不变
            bool installed = IsInstalledVersion();
            foreach (var a in assets.EnumerateArray())
            {
                string name = a.TryGetProperty("name", out var n) ? (n.GetString() ?? "") : "";
                string url2 = a.TryGetProperty("browser_download_url", out var u) ? (u.GetString() ?? "") : "";
                long size = a.TryGetProperty("size", out var s) && s.TryGetInt64(out long sz) ? sz : 0;
                string dgPatch = a.TryGetProperty("digest", out var dgEl) ? (dgEl.GetString() ?? "") : "";
                if (string.IsNullOrEmpty(url2)) continue;
                // 增量补丁 zip 不再使用，直接跳过，只挑安装包/便携 exe
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                bool isPortable = name.Contains("portable", StringComparison.OrdinalIgnoreCase);
                bool isInstaller = !isPortable && (name.Contains("安装包") || name.Contains("setup", StringComparison.OrdinalIgnoreCase)
                                   || name.Contains("install", StringComparison.OrdinalIgnoreCase));
                bool wantMatch = installed ? isInstaller : isPortable;
                bool curMatch = installed ? info.IsInstaller : info.IsPortable;
                bool better = info.AssetUrl.Length == 0
                              || (wantMatch && !curMatch)
                              || (wantMatch == curMatch && size > info.Size);
                if (better)
                {
                    info.AssetName = name;
                    info.AssetUrl = url2;
                    info.Size = size;
                    info.IsInstaller = isInstaller;
                    info.IsPortable = isPortable;
                    info.Digest = a.TryGetProperty("digest", out var dg) ? (dg.GetString() ?? "") : "";
                }
            }
        }
        if (string.IsNullOrEmpty(info.AssetUrl))
            throw new InvalidOperationException("最新版本 " + info.Tag + " 里没有可下载的 exe 文件。");
        return info;
    }

    /// <summary>下载新版到临时目录，返回本地路径。</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, Action<long, long> progress, CancellationToken ct)
    {
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudioUpdate");
        Directory.CreateDirectory(dir);
        // 只取文件名，防止远程给的名字里带 ..\ 把文件写到临时目录外面
        string safeName = string.IsNullOrWhiteSpace(info.AssetName) ? "VideoStudio_new.exe" : Path.GetFileName(info.AssetName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "VideoStudio_new.exe";
        string path = Path.Combine(dir, safeName);
        if (File.Exists(path)) { try { File.Delete(path); } catch { } }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(30));

        using var resp = await Http.GetAsync(info.AssetUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        resp.EnsureSuccessStatusCode();
        long total = info.Size > 0 ? info.Size : (resp.Content.Headers.ContentLength ?? 0);

        using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, true))
        {
            var buf = new byte[1 << 20];
            long got = 0;
            int n;
            while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), cts.Token);
                got += n;
                progress(got, total);
            }
            await fs.FlushAsync(cts.Token);
        }

        // 完整性校验：GitHub 资产自带 sha256，防止下载被截断或替换
        if (info.Digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            using var sha = System.Security.Cryptography.SHA256.Create();
            using var rs = File.OpenRead(path);
            string hex = Convert.ToHexString(sha.ComputeHash(rs)).ToLowerInvariant();
            string expect = info.Digest.Substring(7).Trim().ToLowerInvariant();
            if (hex != expect)
            {
                try { File.Delete(path); } catch { }
                throw new InvalidOperationException("下载的文件校验不通过，可能被中断或网络替换，已丢弃。请重试。");
            }
        }

        // 最后一道保险：下载结果必须是真 exe（≥1MB 且开头是 MZ）。
        // 万一被跳到限流页/登录页，拿到的是 HTML，绝不能拿它去覆盖程序。
        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < 1_000_000)
        {
            long sz = fi.Exists ? fi.Length : 0;
            try { File.Delete(path); } catch { }
            throw new InvalidOperationException($"下载不完整（只有 {sz / 1024} KB），可能被网络拦截或服务器限流，请稍后重试。");
        }
        try
        {
            using var head = File.OpenRead(path);
            var sig = new byte[2];
            if (head.Read(sig, 0, 2) == 2 && (sig[0] != (byte)'M' || sig[1] != (byte)'Z'))
            {
                head.Dispose();
                try { File.Delete(path); } catch { }
                throw new InvalidOperationException("下载到的不是程序文件（可能跳到了拦截/登录页面），已丢弃。请稍后重试，或用「下载页」手动下载。");
            }
        }
        catch (InvalidOperationException) { throw; }
        catch { }
        return path;
    }

    // ───────────────────────── 增量更新（只下改动的文件） ─────────────────────────

    public sealed class PatchFile
    {
        public string Source = "";       // 电脑上的来源文件（解出来的补丁文件，或本机引擎缓存）
        public string RelativeDest = ""; // 相对程序目录的目标路径，如 VideoStudio.dll、tools\ffmpeg.exe
    }

    private static string Sha256File(string path)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
    }

    /// <summary>程序目录能不能直接写（装在 Program Files 之类只读位置就不走增量，改走完整安装包）。</summary>
    public static bool CanWriteInstallDir()
    {
        try
        {
            string dir = AppContext.BaseDirectory;
            string probe = Path.Combine(dir, ".vs_write_test_" + Environment.ProcessId);
            using (var fs = new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 16, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch { return false; }
    }

    /// <summary>下载增量补丁包（小 zip）到临时目录，返回路径。</summary>
    public static async Task<string> DownloadPatchAsync(UpdateInfo info, Action<long, long> progress, CancellationToken ct)
    {
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudioUpdate");
        Directory.CreateDirectory(dir);
        string safeName = Path.GetFileName(string.IsNullOrWhiteSpace(info.PatchName) ? "VideoStudio_patch.zip" : info.PatchName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "VideoStudio_patch.zip";
        string path = Path.Combine(dir, safeName);
        if (File.Exists(path)) { try { File.Delete(path); } catch { } }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(15));

        using var resp = await Http.GetAsync(info.PatchUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        resp.EnsureSuccessStatusCode();
        long total = info.PatchSize > 0 ? info.PatchSize : (resp.Content.Headers.ContentLength ?? 0);

        using var src = await resp.Content.ReadAsStreamAsync(cts.Token);
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20, true))
        {
            var buf = new byte[1 << 16];
            long got = 0;
            int n;
            while ((n = await src.ReadAsync(buf, cts.Token)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), cts.Token);
                got += n;
                progress(got, total);
            }
            await fs.FlushAsync(cts.Token);
        }

        var fi = new FileInfo(path);
        if (!fi.Exists || fi.Length < 256)
        {
            try { File.Delete(path); } catch { }
            throw new InvalidOperationException("增量补丁下载不完整，改用完整安装包。");
        }
        try
        {
            using var head = File.OpenRead(path);
            var sig = new byte[2];
            if (head.Read(sig, 0, 2) != 2 || sig[0] != (byte)'P' || sig[1] != (byte)'K')
            {
                head.Dispose();
                try { File.Delete(path); } catch { }
                throw new InvalidOperationException("下载到的不是增量补丁文件（可能跳到拦截页），改用完整安装包。");
            }
        }
        catch (InvalidOperationException) { throw; }
        catch { }

        if (!string.IsNullOrWhiteSpace(info.PatchSha256))
        {
            string expect = info.PatchSha256.Trim().ToLowerInvariant();
            if (expect.StartsWith("sha256:")) expect = expect.Substring(7);
            if (expect.Length == 64)
            {
                string hex = Sha256File(path);
                if (hex != expect)
                {
                    try { File.Delete(path); } catch { }
                    throw new InvalidOperationException("增量补丁校验不通过，已丢弃，改用完整安装包。");
                }
            }
        }
        return path;
    }

    /// <summary>
    /// 拆开增量补丁：按包里的 manifest.txt（每行 sha256|大小|相对路径）逐个核对本机已有文件，
    /// 只有「本机没有或内容不一样」的文件才需要替换；返回待替换清单（源文件已解到临时目录）。
    /// 如果缺的文件补丁里没有、本机也缓存不到，抛异常让调用方退回完整安装包。
    /// </summary>
    public static List<PatchFile> PreparePatchFiles(string patchZip, string installDir)
    {
        installDir = Path.GetFullPath(installDir).TrimEnd('\\');
        string extDir = Path.Combine(Path.GetTempPath(), "vspatch_" + Environment.ProcessId);
        try { if (Directory.Exists(extDir)) Directory.Delete(extDir, true); } catch { }
        Directory.CreateDirectory(extDir);

        var list = new List<PatchFile>();
        using var zip = ZipFile.OpenRead(patchZip);
        ZipArchiveEntry man = null;
        var entries = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in zip.Entries)
        {
            string name = e.FullName.Replace('\\', '/');
            if (name.EndsWith("/")) continue;
            if (name.Equals("manifest.txt", StringComparison.OrdinalIgnoreCase)) { man = e; continue; }
            if (name.StartsWith("files/", StringComparison.OrdinalIgnoreCase)) entries[name.Substring(6)] = e;
        }
        if (man == null) throw new InvalidOperationException("增量补丁里没有文件清单，改用完整安装包。");

        int manifestCount = 0;
        using (var reader = new StreamReader(man.Open(), Encoding.UTF8))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                line = line.Trim().TrimEnd('\r');
                if (line.Length == 0) continue;
                var p = line.Split('|');
                if (p.Length < 3) continue;
                string hash = p[0].Trim().ToLowerInvariant();
                if (!long.TryParse(p[1].Trim(), out long size) || size < 0) continue;
                string rel = p[2].Trim().Replace('\\', '/');
                if (rel.Length == 0 || rel.StartsWith("/") || rel.Contains("..") || Path.IsPathRooted(rel)) continue;
                manifestCount++;

                string dest = Path.Combine(installDir, rel.Replace('/', Path.DirectorySeparatorChar));
                bool same = false;
                try
                {
                    var fi = new FileInfo(dest);
                    if (fi.Exists && fi.Length == size) same = Sha256File(dest) == hash;
                }
                catch { }
                if (same) continue;

                if (entries.TryGetValue(rel, out var ze))
                {
                    string src = Path.Combine(extDir, rel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(src));
                    ze.ExtractToFile(src, true);
                    if (size > 0 && Sha256File(src) != hash)
                        throw new InvalidOperationException("增量补丁里的文件校验不通过（" + rel + "），改用完整安装包。");
                    list.Add(new PatchFile { Source = src, RelativeDest = rel });
                }
                else
                {
                    // 补丁包没带它，但本机缺（典型：2.08→2.09 打包方式换了，ffmpeg / yt-dlp 原本嵌在旧版主程序里）。
                    // 先试从当前正在运行的旧版程序里自带的资源解出来（不占网络），再去本机缓存找同内容文件。
                    bool found = false;
                    if (rel.StartsWith("tools/", StringComparison.OrdinalIgnoreCase))
                    {
                        string tool = Path.GetFileName(rel);
                        try
                        {
                            var asm = System.Reflection.Assembly.GetExecutingAssembly();
                            using var res = asm.GetManifestResourceStream(tool)
                                            ?? (tool.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                                                ? asm.GetManifestResourceStream(Path.GetFileNameWithoutExtension(tool) + ".bin")
                                                : null);
                            if (res != null)
                            {
                                string tmp = Path.Combine(extDir, "_embedded_" + tool);
                                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                                    res.CopyTo(fs);
                                if (new FileInfo(tmp).Length == size && Sha256File(tmp) == hash)
                                {
                                    list.Add(new PatchFile { Source = tmp, RelativeDest = rel });
                                    found = true;
                                }
                            }
                        }
                        catch { }
                    }
                    if (!found)
                    {
                        string cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "bin", Path.GetFileName(rel));
                        try
                        {
                            if (rel.StartsWith("tools/", StringComparison.OrdinalIgnoreCase) && File.Exists(cache)
                                && new FileInfo(cache).Length == size && Sha256File(cache) == hash)
                            {
                                list.Add(new PatchFile { Source = cache, RelativeDest = rel });
                                found = true;
                            }
                        }
                        catch { }
                    }
                    if (!found) throw new InvalidOperationException("增量补丁里缺少需要的文件（" + rel + "），改用完整安装包。");
                }
            }
        }
        if (manifestCount == 0) throw new InvalidOperationException("增量补丁清单是空的，改用完整安装包。");
        return list;
    }

    /// <summary>退出后用临时 PowerShell 脚本把增量文件逐个覆盖进程序目录再启动；失败会提示并重新打开旧版。</summary>
    public static void ApplyPatchAndRestart(List<PatchFile> files, string tempExtractDir)
    {
        string cur = Environment.ProcessPath;
        if (string.IsNullOrEmpty(cur)) cur = Application.ExecutablePath;
        string installDir = Path.GetDirectoryName(cur) ?? AppContext.BaseDirectory;
        string ps1 = Path.Combine(Path.GetTempPath(), "vs_apply_patch.ps1");
        string qCur = "'" + cur.Replace("'", "''") + "'";
        string qExt = "'" + (tempExtractDir ?? "").Replace("'", "''") + "'";
        string qDir = "'" + installDir.Replace("'", "''") + "'";

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("$dir = " + qDir);
        sb.AppendLine("Start-Sleep -Milliseconds 900");
        var arr = new List<string>();
        foreach (var f in files)
        {
            string dst = Path.Combine(installDir, f.RelativeDest.Replace('/', Path.DirectorySeparatorChar));
            string qS = "'" + f.Source.Replace("'", "''") + "'";
            string qD = "'" + dst.Replace("'", "''") + "'";
            arr.Add("  @(" + qS + ", " + qD + ")");
        }
        sb.AppendLine("$pairs = @(");
        sb.AppendLine(string.Join(",\r\n", arr));
        sb.AppendLine(")");
        sb.AppendLine("$ok = $false");
        sb.AppendLine("$n = 0");
        sb.AppendLine("while ($n -lt 200 -and -not $ok) {");
        sb.AppendLine("  $ok = $true");
        sb.AppendLine("  foreach ($p in $pairs) {");
        sb.AppendLine("    try {");
        sb.AppendLine("      $d = [IO.Path]::GetDirectoryName($p[1]); if (-not (Test-Path -LiteralPath $d)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }");
        sb.AppendLine("      [IO.File]::Copy($p[0], $p[1], $true)");
        sb.AppendLine("    } catch { $ok = $false }");
        sb.AppendLine("  }");
        sb.AppendLine("  if (-not $ok) { Start-Sleep -Milliseconds 900; $n++ }");
        sb.AppendLine("}");
        sb.AppendLine("if (-not $ok) {");
        sb.AppendLine("  Add-Type -AssemblyName PresentationFramework");
        sb.AppendLine("  [System.Windows.MessageBox]::Show('增量更新没有成功（文件被占用或没权限）。请重新打开程序，再点一次「检查更新」就会用完整安装包安装。','超清视频工坊更新') | Out-Null");
        sb.AppendLine("  Start-Process -FilePath " + qCur);
        sb.AppendLine("} else {");
        sb.AppendLine("  Start-Process -FilePath $dir\\VideoStudio.exe");
        sb.AppendLine("  if (" + qExt + " -ne '') { Remove-Item -LiteralPath " + qExt + " -Recurse -Force }");
        sb.AppendLine("}");
        sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force");
        File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));

        Process.Start(new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    /// <summary>
    /// 退出后用一段临时 PowerShell 脚本把新 exe 覆盖到自身位置再启动；
    /// 文件被占用时反复重试，最多约 2 分钟。
    /// （不用 bat：中文路径在 cmd 里编码极易出错，PS 脚本带 BOM 最稳）
    /// </summary>
    public static void ApplyAndRestart(string newExe)
    {
        string cur = Environment.ProcessPath;
        if (string.IsNullOrEmpty(cur)) cur = Application.ExecutablePath;

        string ps1 = Path.Combine(Path.GetTempPath(), "vs_apply_update.ps1");
        string qNew = "'" + newExe.Replace("'", "''") + "'";
        string qCur = "'" + cur.Replace("'", "''") + "'";

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("Start-Sleep -Milliseconds 900");
        sb.AppendLine("$n = 0");
        sb.AppendLine("while ($n -lt 200) {");
        sb.AppendLine("  try { [IO.File]::Copy(" + qNew + ", " + qCur + ", $true); break } catch { Start-Sleep -Milliseconds 900; $n++ }");
        sb.AppendLine("}");
        sb.AppendLine("if ($n -ge 200) {");
        sb.AppendLine("  Add-Type -AssemblyName PresentationFramework");
        sb.AppendLine("  [System.Windows.MessageBox]::Show('更新失败：旧程序一直占用文件，请手动把下载好的新版覆盖过去。','超清视频工坊更新') | Out-Null");
        sb.AppendLine("  Start-Process -FilePath " + qCur);
        sb.AppendLine("} else {");
        sb.AppendLine("  Start-Process -FilePath " + qCur);
        sb.AppendLine("  Remove-Item -LiteralPath " + qNew + " -Force");
        sb.AppendLine("}");
        sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force");
        File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));

        Process.Start(new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    /// <summary>
    /// 静默安装安装包：先等本程序退出（3 秒），再跑安装包，
    /// 装完自己把新版启起来（静默安装时 Inno 的 postinstall 不会执行，必须脚本里补这一步）。
    /// </summary>
    public static void RunInstaller(string installerPath)
    {
        string ps1 = Path.Combine(Path.GetTempPath(), "vs_run_installer.ps1");
        string q = "'" + installerPath.Replace("'", "''") + "'";

        var sb = new StringBuilder();
        sb.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        sb.AppendLine("Start-Sleep -Seconds 3");
        sb.AppendLine("Start-Process -FilePath " + q + " -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/NOCANCEL','/SP-' -Wait");
        sb.AppendLine("$exe = ''");
        sb.AppendLine("foreach ($k in @('HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{B7E3F2A1-6C4A-4D9E-9F2A-3D5B7C8E9001}_is1','HKLM:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\{B7E3F2A1-6C4A-4D9E-9F2A-3D5B7C8E9001}_is1')) {");
        sb.AppendLine("  $p = Get-ItemProperty -Path $k -ErrorAction SilentlyContinue");
        sb.AppendLine("  if ($p.InstallLocation) { $c = Join-Path $p.InstallLocation 'VideoStudio.exe'; if (Test-Path -LiteralPath $c) { $exe = $c; break } }");
        sb.AppendLine("}");
        sb.AppendLine("if ($exe -eq '') {");
        sb.AppendLine("  $c = Join-Path $env:LOCALAPPDATA 'Programs\\VideoStudio\\VideoStudio.exe'; if (Test-Path -LiteralPath $c) { $exe = $c }");
        sb.AppendLine("}");
        sb.AppendLine("if ($exe -ne '') { Start-Process -FilePath $exe }");
        sb.AppendLine("Remove-Item -LiteralPath $PSCommandPath -Force");
        File.WriteAllText(ps1, sb.ToString(), new UTF8Encoding(true));

        Process.Start(new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + ps1 + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
    }

    /// <summary>
    /// 当前程序是不是「安装版」：从安装目录启动（有对应卸载项）就算安装版，
    /// 否则就是用户自己放着的免安装 exe。
    /// </summary>
    public static bool IsInstalledVersion()
    {
        try
        {
            string cur = Environment.ProcessPath ?? Application.ExecutablePath;
            if (string.IsNullOrEmpty(cur)) return false;
            string curDir = (Path.GetDirectoryName(Path.GetFullPath(cur)) ?? "").TrimEnd('\\');

            foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            {
                foreach (var root in new[]
                {
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                })
                {
                    try
                    {
                        using var k = hive.OpenSubKey(root + @"\{B7E3F2A1-6C4A-4D9E-9F2A-3D5B7C8E9001}_is1");
                        if (k?.GetValue("InstallLocation") is string dir && !string.IsNullOrWhiteSpace(dir))
                        {
                            string d = (Path.GetFullPath(dir) ?? "").TrimEnd('\\');
                            if (string.Equals(d, curDir, StringComparison.OrdinalIgnoreCase)) return true;
                        }
                    }
                    catch { }
                }
            }

            // 兜底：装在常见的安装目录下也当安装版
            string low = curDir.ToLowerInvariant();
            if (low.Contains(@"\appdata\local\programs\") || low.Contains(@"\program files")) return true;
            return false;
        }
        catch { return false; }
    }

    /// <summary>
    /// 免安装版的更新：把已下载的便携包（Inno 便携解包器）静默解到临时目录，
    /// 返回解出来的 VideoStudio.exe 路径；调用方再用 ApplyAndRestart 覆盖自身。
    /// </summary>
    public static async Task<string> UnpackFromPackAsync(string packPath, UpdateInfo info, CancellationToken ct)
    {
        string outDir = Path.Combine(Path.GetTempPath(), "vsport_" + (info.Version > 0 ? info.Version.ToString() : "new"));
        try { if (Directory.Exists(outDir)) Directory.Delete(outDir, true); } catch { }
        Directory.CreateDirectory(outDir);

        var psi = new ProcessStartInfo(packPath,
            "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /NOICONS /SP- /DIR=\"" + outDir + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动便携更新包。");
        using var reg = ct.Register(() => { try { if (!p.HasExited) p.Kill(true); } catch { } });
        bool exited = await Task.Run(() => p.WaitForExit(240000), ct).ConfigureAwait(false);
        if (!exited)
        {
            try { p.Kill(true); } catch { }
            throw new InvalidOperationException("便携更新包解压超时（4 分钟）。");
        }

        string exe = Path.Combine(outDir, "VideoStudio.exe");
        var fi = new FileInfo(exe);
        // 文件夹版主程序本身只有约 190KB（依赖 dll 都在旁边），不能再按 1MB 判活；
        // 改看：文件存在、大于 40KB、开头是 MZ 头，单文件版和文件夹版都能认出来。
        if (!fi.Exists || fi.Length < 40960)
            throw new InvalidOperationException("便携更新包没有解出可用的程序文件，已放弃本次更新。");
        try
        {
            using var fs = fi.OpenRead();
            var head = new byte[2];
            if (fs.Read(head, 0, 2) != 2 || head[0] != 'M' || head[1] != 'Z')
                throw new InvalidOperationException("便携更新包解出的程序文件已损坏，已放弃本次更新。");
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationException("便携更新包解出的程序文件读取失败：" + ex.Message, ex);
        }
        return exe;
    }

    /// <summary>安装完后找到安装目录里的 exe 并启动（Inno Setup 的 uninstall 键）。</summary>
    public static string FindInstalledExe()
    {
        try
        {
            // 安装目录可能写在 HKCU，也可能写在 HKLM（或 32 位兼容节点），四处都要查，
            // 只查 HKCU 会漏掉装到 Program Files 的情况，装完拉不起新版。
            foreach (var hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            {
                foreach (var root in new[]
                {
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                })
                {
                    try
                    {
                        using var k = hive.OpenSubKey(root + @"\{B7E3F2A1-6C4A-4D9E-9F2A-3D5B7C8E9001}_is1");
                        if (k == null) continue;

                        string dir = k.GetValue("InstallLocation") as string;
                        if (string.IsNullOrWhiteSpace(dir))
                        {
                            // 兜底：InstallLocation 空时，从 DisplayIcon 里抠出 exe 所在目录
                            var icon = k.GetValue("DisplayIcon") as string;
                            if (!string.IsNullOrWhiteSpace(icon))
                            {
                                var raw = icon.Trim().Trim('"').Split(',')[0];
                                if (!string.IsNullOrWhiteSpace(raw)) dir = Path.GetDirectoryName(raw);
                            }
                        }
                        if (string.IsNullOrWhiteSpace(dir)) continue;

                        string exe = Path.Combine(dir, "VideoStudio.exe");
                        if (File.Exists(exe)) return exe;
                    }
                    catch { }
                }
            }
        }
        catch { }
        return null;
    }

    public static string Truncate(string s, int len)
        => string.IsNullOrEmpty(s) ? "" : (s.Length <= len ? s : s.Substring(0, len) + "…");
}
