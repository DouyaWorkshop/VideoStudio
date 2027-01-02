using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VideoStudio;

/// <summary>
/// 自己写的在线视频解析/下载器（不依赖 yt-dlp）：
/// 思路是学 yt-dlp 的做法——按站点分别找「视频信息接口 / 网页里的视频流地址」，拿到直链后用 HttpClient 下载，
/// B站是 DASH（画面和声音分开的两条流）时下载完再用内置 ffmpeg 原样装进 MP4（不重压）。
/// 目前支持：B站（BV/av/b23.tv 短链）、抖音（v.douyin.com 短链、/video/ID）、小红书（xhslink 短链、/explore/ID）。
/// </summary>
public static class OnlineDownloader
{
    private const string UaPc = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36";
    private const string UaMobile = "Mozilla/5.0 (iPhone; CPU iPhone OS 16_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/16.6 Mobile/15E148 Safari/604.1";

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            UseCookies = true
        };
        var c = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        c.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-CN,zh;q=0.9");
        return c;
    }

    private sealed class Media
    {
        public string Title = "";
        public double Duration;
        public int MaxHeight;
        public string Id = "";
        public string VideoUrl = "";      // 单条直链（抖音/小红书/老式 B站 flv）
        public string AudioUrl = "";      // B站 DASH 的声音流
        public string Referer = "";
        public string UserAgent = UaPc;
    }

    public static bool IsSupportedUrl(string url)
    {
        string u = (url ?? "").Trim().ToLowerInvariant();
        return u.Contains("bilibili.com") || u.Contains("b23.tv")
            || u.Contains("douyin.com") || u.Contains("iesdouyin.com")
            || u.Contains("xiaohongshu.com") || u.Contains("xhslink.com");
    }

    /// <summary>解析链接，返回标题/时长/最高清晰度（给下载对话框显示）。</summary>
    public static async Task<OnlineVideoInfo> ProbeAsync(string url, CancellationToken ct)
    {
        var m = await ParseAsync(url, 0, ct).ConfigureAwait(false);
        return new OnlineVideoInfo { Title = m.Title, Duration = m.Duration, MaxHeight = m.MaxHeight, Url = url };
    }

    /// <summary>解析并下载到 outDir，返回下载好的 mp4 路径。quality: 0 最佳 / 1 1080P / 2 720P / 3 480P。</summary>
    public static async Task<string> DownloadAsync(string url, int quality, string outDir, string ffmpeg,
        Action<double> onProgress, CancellationToken ct)
    {
        Directory.CreateDirectory(outDir);
        var m = await ParseAsync(url, quality, ct).ConfigureAwait(false);

        string safeTitle = Sanitize(m.Title);
        if (string.IsNullOrWhiteSpace(safeTitle)) safeTitle = "视频";
        string baseName = safeTitle + (string.IsNullOrEmpty(m.Id) ? "" : " [" + m.Id + "]");
        string outPath = Path.Combine(outDir, baseName + ".mp4");
        int idx = 2;
        while (File.Exists(outPath)) outPath = Path.Combine(outDir, baseName + " (" + idx++ + ").mp4");

        if (!string.IsNullOrEmpty(m.AudioUrl))
        {
            // B站 DASH：画面流 + 声音流分开下，再原样合成 MP4
            string tmp = Path.Combine(Path.GetTempPath(), "VideoStudioOnline_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string vFile = Path.Combine(tmp, "video.m4s");
                string aFile = Path.Combine(tmp, "audio.m4s");
                long vLen = await DownloadToFileAsync(m.VideoUrl, vFile, m.Referer, m.UserAgent, p => onProgress?.Invoke(p * 0.90), ct).ConfigureAwait(false);
                long aLen = await DownloadToFileAsync(m.AudioUrl, aFile, m.Referer, m.UserAgent, p => onProgress?.Invoke(90 + p * 0.07), ct).ConfigureAwait(false);
                if (vLen < 1024) throw new InvalidOperationException("下载到的视频流是空的，可能链接已过期或被风控。");

                onProgress?.Invoke(97);
                await MergeAsync(ffmpeg, vFile, aFile, outPath, ct).ConfigureAwait(false);
                onProgress?.Invoke(100);
                return outPath;
            }
            catch
            {
                TryDelete(outPath);
                throw;
            }
            finally { try { Directory.Delete(tmp, true); } catch { } }
        }

        try
        {
            await DownloadToFileAsync(m.VideoUrl, outPath, m.Referer, m.UserAgent, p => onProgress?.Invoke(p * 100), ct).ConfigureAwait(false);
            onProgress?.Invoke(100);
            return outPath;
        }
        catch
        {
            TryDelete(outPath);
            throw;
        }
    }

    // ──────────────────────────── 各站点解析 ────────────────────────────

    private static async Task<Media> ParseAsync(string rawUrl, int quality, CancellationToken ct)
    {
        string url = (rawUrl ?? "").Trim();
        if (url.Length == 0) throw new InvalidOperationException("链接是空的。");
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
        string low = url.ToLowerInvariant();

        if (low.Contains("bilibili.com") || low.Contains("b23.tv")) return await ParseBilibiliAsync(url, quality, ct).ConfigureAwait(false);
        if (low.Contains("douyin.com") || low.Contains("iesdouyin.com")) return await ParseDouyinAsync(url, ct).ConfigureAwait(false);
        if (low.Contains("xiaohongshu.com") || low.Contains("xhslink.com")) return await ParseXhsAsync(url, ct).ConfigureAwait(false);
        throw new InvalidOperationException("暂时只支持 B站、抖音、小红书 的链接（带短链也可以）。");
    }

    private static int QualityLimit(int quality) => quality switch { 1 => 1080, 2 => 720, 3 => 480, _ => 0 };

    // ── B站 ──
    private static async Task<Media> ParseBilibiliAsync(string url, int quality, CancellationToken ct)
    {
        string finalUrl = url;
        if (url.Contains("b23.tv")) finalUrl = await ResolveFinalUrlAsync(url, UaPc, ct).ConfigureAwait(false);

        string bvid = "";
        long aid = 0;
        var mb = Regex.Match(finalUrl, @"(BV[0-9A-Za-z]{10})", RegexOptions.IgnoreCase);
        if (mb.Success)
        {
            bvid = "BV" + mb.Groups[1].Value.Substring(2);
        }
        else
        {
            var ma = Regex.Match(finalUrl, @"/av(\d+)", RegexOptions.IgnoreCase);
            if (ma.Success) long.TryParse(ma.Groups[1].Value, out aid);
        }
        if (bvid.Length == 0 && aid == 0)
            throw new InvalidOperationException("没在链接里找到 BV 号或 av 号，请复制 B站视频播放页的链接。");

        int pageNo = 1;
        var mp = Regex.Match(finalUrl, @"[?&]p=(\d+)");
        if (mp.Success) int.TryParse(mp.Groups[1].Value, out pageNo);
        if (pageNo < 1) pageNo = 1;

        string viewUrl = "https://api.bilibili.com/x/web-interface/view?" + (bvid.Length > 0 ? "bvid=" + bvid : "aid=" + aid);
        using var viewDoc = JsonDocument.Parse(await GetStringAsync(viewUrl, "https://www.bilibili.com/", UaPc, ct).ConfigureAwait(false));
        var vr = viewDoc.RootElement;
        int code = vr.TryGetProperty("code", out var cv) && cv.TryGetInt32(out int c0) ? c0 : -1;
        if (code != 0) throw new InvalidOperationException("B站说：" + (vr.TryGetProperty("message", out var mv) ? mv.GetString() : "视频不存在或需要登录"));
        var data = vr.GetProperty("data");
        var media = new Media
        {
            Title = data.TryGetProperty("title", out var tv) ? (tv.GetString() ?? "") : "",
            Referer = "https://www.bilibili.com/",
            UserAgent = UaPc,
            Id = bvid.Length > 0 ? bvid : ("av" + aid)
        };
        if (data.TryGetProperty("duration", out var dv) && dv.TryGetInt32(out int dur)) media.Duration = dur;
        if (bvid.Length == 0 && data.TryGetProperty("bvid", out var bv)) media.Id = bv.GetString() ?? media.Id;

        string cid = "";
        if (data.TryGetProperty("pages", out var pages) && pages.ValueKind == JsonValueKind.Array)
        {
            var arr = pages.EnumerateArray().ToList();
            int pi = Math.Min(pageNo, Math.Max(1, arr.Count)) - 1;
            if (pi >= 0 && pi < arr.Count)
            {
                var pg = arr[pi];
                if (pg.TryGetProperty("cid", out var pc) && pc.TryGetInt64(out long pcid)) cid = pcid.ToString();
                if (pg.TryGetProperty("part", out var pn) && arr.Count > 1)
                {
                    string part = pn.GetString() ?? "";
                    if (part.Length > 0) media.Title += " - P" + (pi + 1) + " " + part;
                }
                if (pg.TryGetProperty("duration", out var pd) && pd.TryGetInt32(out int pdur)) media.Duration = pdur;
            }
        }
        if (cid.Length == 0 && data.TryGetProperty("cid", out var cidEl) && cidEl.TryGetInt64(out long cid0)) cid = cid0.ToString();
        if (cid.Length == 0) throw new InvalidOperationException("没拿到 B站的视频分P编号（cid）。");

        string playUrl = $"https://api.bilibili.com/x/player/playurl?{(bvid.Length > 0 ? "bvid=" + bvid : "aid=" + aid)}&cid={cid}&qn=127&fnval=4048&fourk=1&try_look=1";
        using var playDoc = JsonDocument.Parse(await GetStringAsync(playUrl, "https://www.bilibili.com/", UaPc, ct).ConfigureAwait(false));
        var pr = playDoc.RootElement;
        int pcode = pr.TryGetProperty("code", out var pcv) && pcv.TryGetInt32(out int pc0) ? pc0 : -1;
        if (pcode != 0) throw new InvalidOperationException("B站取播放地址失败：" + (pr.TryGetProperty("message", out var pm) ? pm.GetString() : "未知原因"));
        var pdata = pr.GetProperty("data");

        if (pdata.TryGetProperty("dash", out var dash) && dash.ValueKind == JsonValueKind.Object)
        {
            int maxH = 0;
            string bestV = ""; int bestVScore = -1;
            string limitV = ""; int limitVScore = -1;
            int limit = QualityLimit(quality);
            if (dash.TryGetProperty("video", out var vids) && vids.ValueKind == JsonValueKind.Array)
            {
                foreach (var v in vids.EnumerateArray())
                {
                    int h = v.TryGetProperty("height", out var he) && he.TryGetInt32(out int hh) ? hh : 0;
                    if (h > maxH) maxH = h;
                    string codecs = v.TryGetProperty("codecs", out var ce) ? (ce.GetString() ?? "") : "";
                    long bw = v.TryGetProperty("bandwidth", out var be) && be.TryGetInt64(out long b0) ? b0 : 0;
                    string u = GetFirstUrl(v);
                    if (u.Length == 0) continue;
                    // 选片规则：优先 H.264(avc1) 兼容性最好；同高度/编码下码率高的优先
                    int score = h * 1000 + (codecs.StartsWith("avc", StringComparison.OrdinalIgnoreCase) ? 500 : 0) + (int)Math.Min(499, bw / 20000);
                    if (score > bestVScore) { bestVScore = score; bestV = u; }
                    if (limit > 0 && h <= limit && score > limitVScore) { limitVScore = score; limitV = u; }
                }
            }
            if (limit > 0 && limitV.Length > 0) bestV = limitV;   // 用户选了清晰度上限就按上限来，没有比它低的就用最高的
            if (bestV.Length == 0) throw new InvalidOperationException("B站没返回可用的视频流（可能需要大会员或登录）。");
            string bestA = "";
            long bestABw = -1;
            if (dash.TryGetProperty("audio", out var auds) && auds.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in auds.EnumerateArray())
                {
                    long bw = a.TryGetProperty("bandwidth", out var abe) && abe.TryGetInt64(out long ab0) ? ab0 : 0;
                    string u = GetFirstUrl(a);
                    if (u.Length > 0 && bw > bestABw) { bestABw = bw; bestA = u; }
                }
            }
            media.MaxHeight = maxH;
            media.VideoUrl = bestV;
            media.AudioUrl = bestA;
            if (maxH > 0 && media.Duration <= 0 && pdata.TryGetProperty("timelength", out var tl) && tl.TryGetInt64(out long tlm))
                media.Duration = tlm / 1000.0;
            return media;
        }

        if (pdata.TryGetProperty("durl", out var dur2) && dur2.ValueKind == JsonValueKind.Array && dur2.GetArrayLength() > 0)
        {
            string u = GetFirstUrl(dur2[0]);
            if (u.Length == 0) throw new InvalidOperationException("B站返回的播放地址是空的。");
            media.VideoUrl = u;
            media.AudioUrl = "";
            media.MaxHeight = 1080;
            return media;
        }
        throw new InvalidOperationException("B站返回的数据里没有可以下载的视频流。");
    }

    // ── 抖音 ──
    private static async Task<Media> ParseDouyinAsync(string url, CancellationToken ct)
    {
        string finalUrl = url;
        if (url.Contains("v.douyin.com") || url.Contains("url.cn"))
            finalUrl = await ResolveFinalUrlAsync(url, UaMobile, ct).ConfigureAwait(false);

        var mid = Regex.Match(finalUrl, @"/(?:video|note)/(\d{8,})");
        if (!mid.Success) mid = Regex.Match(finalUrl, @"[?&](?:modal_id|vid)=(\d{8,})");
        if (!mid.Success) mid = Regex.Match(url, @"(\d{15,})");
        if (!mid.Success) throw new InvalidOperationException("没从抖音链接里认出视频编号，请复制分享口令里 https://v.douyin.com/… 的链接。");
        string id = mid.Groups[1].Value;

        string referer = "https://www.douyin.com/";
        string html = "";
        Exception lastErr = null;
        foreach (var page in new[]
                 {
                     "https://www.iesdouyin.com/share/video/" + id + "/",
                     "https://www.douyin.com/video/" + id
                 })
        {
            try
            {
                html = await GetStringAsync(page, referer, UaMobile, ct).ConfigureAwait(false);
                if (html.Contains("play_addr") || html.Contains("playAddr") || html.Contains("video")) break;
            }
            catch (Exception ex) { lastErr = ex; }
        }
        if (string.IsNullOrWhiteSpace(html))
            throw new InvalidOperationException("抖音页面打不开：" + (lastErr?.Message ?? "网络错误"));

        string title = "";
        string videoUrl = "";
        double durationSec = 0;

        // 1) 分享页里有 window._ROUTER_DATA = {...}，里面能翻出 play_addr / url_list
        string router = ExtractBalancedJson(html, "_ROUTER_DATA");
        if (router.Length > 0)
        {
            try
            {
                using var doc = JsonDocument.Parse(router);
                WalkJson(doc.RootElement, (name, el) =>
                {
                    if (name == "play_addr" && videoUrl.Length == 0 && el.ValueKind == JsonValueKind.Object)
                    {
                        var u = GetFirstUrl(el);
                        if (u.Length > 0) videoUrl = FixDouyinUrl(u);
                    }
                    if ((name == "desc" || name == "title") && title.Length == 0 && el.ValueKind == JsonValueKind.String)
                    {
                        string s = el.GetString() ?? "";
                        if (s.Trim().Length > 0) title = s.Trim();
                    }
                    if ((name == "duration" || name == "videoDuration") && durationSec <= 0 && el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double dv))
                        durationSec = dv > 10000 ? dv / 1000.0 : dv;
                });
            }
            catch { }
        }

        // 2) 兜底：页面里直接搜 play_addr 的 url_list / url
        if (videoUrl.Length == 0)
        {
            var m1 = Regex.Match(html, @"""play_addr""\s*:\s*\{[^{}]*?""url_list""\s*:\s*\[\s*""([^""]+)""");
            if (m1.Success) videoUrl = FixDouyinUrl(UnescapeJsonString(m1.Groups[1].Value));
        }
        if (videoUrl.Length == 0)
        {
            var m2 = Regex.Match(html, @"""playAddr""\s*:\s*\[\s*\{[^{}]*?""src""\s*:\s*""([^""]+)""");
            if (m2.Success) videoUrl = FixDouyinUrl(UnescapeJsonString(m2.Groups[1].Value));
        }
        if (title.Length == 0)
        {
            var mt = Regex.Match(html, @"""desc""\s*:\s*""((?:\\.|[^""\\])*)""");
            if (mt.Success) title = UnescapeJsonString(mt.Groups[1].Value);
        }
        if (videoUrl.Length == 0)
            throw new InvalidOperationException("抖音这个链接没解析出视频地址（可能被风控/需要验证码/是图文作品），换个视频或稍后再试。");

        return new Media
        {
            Title = title,
            Duration = durationSec,
            MaxHeight = 0,
            Id = id,
            VideoUrl = videoUrl,
            AudioUrl = "",
            Referer = referer,
            UserAgent = UaMobile
        };
    }

    private static string FixDouyinUrl(string u)
    {
        if (string.IsNullOrWhiteSpace(u)) return "";
        u = u.Replace("\\u002F", "/").Replace("\\/", "/").Trim();
        // playwm 是带水印的老地址，换成 play 去水印（yt-dlp 也是这么干的）
        u = u.Replace("playwm", "play");
        if (u.StartsWith("//")) u = "https:" + u;
        return u;
    }

    // ── 小红书 ──
    private static async Task<Media> ParseXhsAsync(string url, CancellationToken ct)
    {
        string finalUrl = url;
        if (url.Contains("xhslink.com")) finalUrl = await ResolveFinalUrlAsync(url, UaMobile, ct).ConfigureAwait(false);

        var mid = Regex.Match(finalUrl, @"/(?:explore|discovery/item|note)/([0-9a-zA-Z]{16,32})");
        if (!mid.Success) mid = Regex.Match(finalUrl, @"[?&]noteId=([0-9a-zA-Z]{16,32})");
        string id = mid.Success ? mid.Groups[1].Value : "";

        string referer = "https://www.xiaohongshu.com/";
        string html = "";
        Exception lastErr = null;
        foreach (var page in new[]
                 {
                     "https://www.xiaohongshu.com/explore/" + id,
                     "https://www.xiaohongshu.com/discovery/item/" + id
                 })
        {
            if (id.Length == 0) break;
            try
            {
                html = await GetStringAsync(page, referer, UaPc, ct).ConfigureAwait(false);
                if (html.Contains("__INITIAL_STATE__") || html.Contains("masterUrl") || html.Contains("originVideoKey")) break;
            }
            catch (Exception ex) { lastErr = ex; }
        }
        if (string.IsNullOrWhiteSpace(html))
            throw new InvalidOperationException("小红书页面打不开：" + (lastErr?.Message ?? "没认出笔记编号"));

        string videoUrl = "", title = "";
        double durationSec = 0;
        string st = ExtractBalancedJson(html, "__INITIAL_STATE__");
        if (st.Length > 0)
        {
            try
            {
                // 小红书的初始状态里有 undefined，标准 JSON 解析器不认，先换成 null
                st = Regex.Replace(st, @"(?<=[:\[,]\s*)undefined(?=\s*[,}\]])", "null");
                using var doc = JsonDocument.Parse(st);
                string originKey = "";
                WalkJson(doc.RootElement, (name, el) =>
                {
                    // 时长字段是数字，要放在字符串过滤之前读取
                    if ((name == "duration" || name == "videoDuration") && durationSec <= 0 &&
                        el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out double durVal) && durVal > 0)
                    {
                        durationSec = durVal > 10000 ? durVal / 1000.0 : durVal;
                    }
                    if (el.ValueKind != JsonValueKind.String) return;
                    string s = el.GetString() ?? "";
                    if (name == "masterUrl" && videoUrl.Length == 0 && s.StartsWith("http")) videoUrl = s;
                    if (name == "originVideoKey" && originKey.Length == 0 && s.Length > 10) originKey = s;
                    if ((name == "title" || name == "desc") && title.Length == 0 && s.Trim().Length > 0) title = s.Trim();
                });
                if (videoUrl.Length == 0 && originKey.Length > 0)
                    videoUrl = originKey.StartsWith("http") ? originKey : "https://sns-video-bd.xhscdn.com/" + originKey.TrimStart('/');
            }
            catch { }
        }
        if (videoUrl.Length == 0)
        {
            var m = Regex.Match(html, @"""masterUrl""\s*:\s*""([^""]+)""");
            if (m.Success) videoUrl = UnescapeJsonString(m.Groups[1].Value).Replace("\\u002F", "/");
        }
        if (videoUrl.Length == 0)
        {
            var m = Regex.Match(html, @"""originVideoKey""\s*:\s*""([^""]+)""");
            if (m.Success) videoUrl = "https://sns-video-bd.xhscdn.com/" + UnescapeJsonString(m.Groups[1].Value).TrimStart('/');
        }
        if (title.Length == 0)
        {
            var mt = Regex.Match(html, @"<title>([^<]+)</title>");
            if (mt.Success) title = mt.Groups[1].Value.Trim();
        }
        if (videoUrl.Length == 0)
            throw new InvalidOperationException("小红书这个链接没解析出视频（可能是图文笔记，或页面要验证码）。");
        if (videoUrl.StartsWith("//")) videoUrl = "https:" + videoUrl;

        return new Media
        {
            Title = title,
            Id = id,
            Duration = durationSec,
            VideoUrl = videoUrl,
            AudioUrl = "",
            Referer = referer,
            UserAgent = UaPc
        };
    }

    // ──────────────────────────── 网络与工具 ────────────────────────────

    private static async Task<string> ResolveFinalUrlAsync(string url, string ua, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.TryAddWithoutValidation("User-Agent", ua);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            return resp.RequestMessage?.RequestUri?.ToString() ?? url;
        }
        catch { return url; }
    }

    private static async Task<string> GetStringAsync(string url, string referer, string ua, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        req.Headers.TryAddWithoutValidation("Referer", referer);
        if (url.Contains("bilibili.com") || url.Contains("bilivideo"))
        {
            string home = "https://www.bilibili.com/";
            req.Headers.TryAddWithoutValidation("Origin", home.TrimEnd('/'));
        }
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException("网站返回错误 " + (int)resp.StatusCode + "，可能被风控或链接失效。");
        return await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
    }

    private static async Task<long> DownloadToFileAsync(string url, string file, string referer, string ua,
        Action<double> progress, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(30));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", ua);
        req.Headers.TryAddWithoutValidation("Referer", string.IsNullOrEmpty(referer) ? url : referer);
        req.Headers.TryAddWithoutValidation("Accept", "*/*");
        // B站 CDN 有的节点要区间请求才给数据
        req.Headers.TryAddWithoutValidation("Range", "bytes=0-");

        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException("下载视频流失败：" + (int)resp.StatusCode);
        long total = resp.Content.Headers.ContentLength ?? 0;
        if (total <= 0)
        {
            try
            {
                var cr = resp.Content.Headers.ContentRange;
                if (cr != null && cr.Length.HasValue) total = cr.Length.Value;
            }
            catch { }
        }
        using var src = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
        long got = 0;
        using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16, true))
        {
            var buf = new byte[1 << 16];
            int n;
            while ((n = await src.ReadAsync(buf, cts.Token).ConfigureAwait(false)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), cts.Token).ConfigureAwait(false);
                got += n;
                if (total > 0) progress?.Invoke(Math.Clamp(got * 1.0 / total, 0, 1));
                else progress?.Invoke(0.5);
            }
            await fs.FlushAsync(cts.Token).ConfigureAwait(false);
        }
        return got;
    }

    private static async Task MergeAsync(string ffmpeg, string video, string audio, string outPath, CancellationToken ct)
    {
        string args = !string.IsNullOrEmpty(audio) && File.Exists(audio) && new FileInfo(audio).Length > 512
            ? $"-hide_banner -loglevel warning -y -i \"{video}\" -i \"{audio}\" -map 0:v:0? -map 1:a:0? -c copy -movflags +faststart -f mp4 \"{outPath}\""
            : $"-hide_banner -loglevel warning -y -i \"{video}\" -map 0:v:0? -map 0:a:0? -c copy -movflags +faststart -f mp4 \"{outPath}\"";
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
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 ffmpeg 合并音视频。");
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(10));
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            throw;
        }
        string err = await errTask.ConfigureAwait(false);
        if (p.ExitCode != 0 || !File.Exists(outPath) || new FileInfo(outPath).Length < 4096)
            throw new InvalidOperationException("合成 MP4 失败：" + (err.Length > 200 ? err.Substring(err.Length - 200) : err));
    }

    /// <summary>从 JSON 对象里取第一个可用 URL：url_list 数组优先，其次 url。</summary>
    private static string GetFirstUrl(JsonElement el)
    {
        if (el.ValueKind != JsonValueKind.Object) return "";
        foreach (var key in new[] { "url_list", "urlList", "backup_url", "backupUrl" })
        {
            if (el.TryGetProperty(key, out var list))
            {
                if (list.ValueKind == JsonValueKind.Array)
                {
                    foreach (var u in list.EnumerateArray())
                    {
                        if (u.ValueKind == JsonValueKind.String)
                        {
                            string s = u.GetString() ?? "";
                            if (s.StartsWith("http")) return s;
                        }
                    }
                }
                else if (list.ValueKind == JsonValueKind.String)
                {
                    string s = list.GetString() ?? "";
                    if (s.StartsWith("http")) return s;
                }
            }
        }
        if (el.TryGetProperty("url", out var uu) && uu.ValueKind == JsonValueKind.String)
        {
            string s = uu.GetString() ?? "";
            if (s.StartsWith("http")) return s;
        }
        if (el.TryGetProperty("baseUrl", out var bu) && bu.ValueKind == JsonValueKind.String)
        {
            string s = bu.GetString() ?? "";
            if (s.StartsWith("http")) return s;
        }
        if (el.TryGetProperty("base_url", out var b2) && b2.ValueKind == JsonValueKind.String)
        {
            string s = b2.GetString() ?? "";
            if (s.StartsWith("http")) return s;
        }
        return "";
    }

    private static string ExtractBalancedJson(string text, string marker)
    {
        int i = text.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return "";
        int start = text.IndexOf('{', i);
        if (start < 0) return "";
        int depth = 0;
        bool inStr = false, esc = false;
        for (int p = start; p < text.Length; p++)
        {
            char c = text[p];
            if (inStr)
            {
                if (esc) esc = false;
                else if (c == '\\') esc = true;
                else if (c == '"') inStr = false;
                continue;
            }
            if (c == '"') inStr = true;
            else if (c == '{') depth++;
            else if (c == '}')
            {
                depth--;
                if (depth == 0) return text.Substring(start, p - start + 1);
            }
        }
        return "";
    }

    private static void WalkJson(JsonElement el, Action<string, JsonElement> visit)
    {
        if (el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                try { visit(prop.Name, prop.Value); } catch { }
                WalkJson(prop.Value, visit);
            }
        }
        else if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray()) WalkJson(item, visit);
        }
    }

    private static string UnescapeJsonString(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try
        {
            using var doc = JsonDocument.Parse("\"" + s + "\"");
            return doc.RootElement.GetString() ?? s;
        }
        catch { return s; }
    }

    private static string Sanitize(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        string s = name.Trim();
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        s = s.Replace('\r', ' ').Replace('\n', ' ').Replace('/', '_').Replace('\\', '_');
        s = Regex.Replace(s, @"\s+", " ").Trim();
        if (s.Length > 80) s = s.Substring(0, 80).Trim();
        return s;
    }

    private static void TryDelete(string path)
    {
        try { if (!string.IsNullOrEmpty(path) && File.Exists(path)) File.Delete(path); } catch { }
    }
}
