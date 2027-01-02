using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace VideoStudio;

public sealed class MainForm : Form
{
    private const string DefaultTip = "提示：已默认开启「HDR 观感增强」；处理顺序已优化，4K 120帧比旧版快约 4 倍（3 秒 1080P 样片约 16 秒）。真 HDR10 为 CPU 10-bit 编码，很慢，建议短片测试。";
    private const string AppTitle = "超清视频工坊";
    private static readonly string AppTitleVersion = AppVersion.TitleWithVersion;

    private sealed class EngineState
    {
        public string Ffmpeg;
        public bool Qsv;
        public string Error;
        public readonly HashSet<string> Available = new(StringComparer.OrdinalIgnoreCase);
    }

    private Task<EngineState> _engineTask;
    private string _ffmpegPath;
    private bool _qsvAvailable;
    private HashSet<string> _availableHw = new(StringComparer.OrdinalIgnoreCase);
    private bool _ready;
    private VideoInfo _info;
    // m4s 分片的配套音频路径（选了 video.m4s 时自动找同目录 audio.m4s）
    private string _m4sAudioPath = "";
    private Image _thumb;
    private bool _processing;
    private CancellationTokenSource _cts;
    private string _lastOutputPath;
    private int _loadToken;
    private readonly Stopwatch _runWatch = new();
    private double _etaLastSeconds, _etaLastElapsed, _etaSmoothedSpeed, _etaLastChange;

    private PreviewBox _preview;
    private Label _fileNameLabel, _infoLabel;
    private TextBox _outDirBox, _outNameBox;
    private ModernButton _browseBtn, _outDirBtn, _onlineBtn, _settingsBtn;
    private bool _remember = true;
    private bool _cleanTempOnExit = true;
    private bool _openFolderOnDone = false;
    private bool _soundOnDone = true;
    private bool _livePreview = false;
    private bool _autoUpdateCheck = true;
    private bool _updateBusy;
    private double _lastPreviewSeek = -1;
    private int _accentIdx = 0;
    private int _threadIdx = 0;
    private static readonly int[] ThreadChoices = { 0, 4 };

    private RoundedPanel _card1, _card2, _card3;
    private ToggleSwitch _tglBlur, _tglUpscale, _tglFps;
    private Picker _grayPicker;
    private Picker _blurMode, _sizePicker, _fpsPicker, _fpsQualityPicker;
    private AccentSlider _blurSlider, _angleSlider, _sharpSlider;
    private Label _blurVal, _angleVal, _sharpVal;
    private Label _blurAngleLabel, _blurHint, _upscaleHint, _fpsHint, _canvasLabel, _fpsInfoLabel;
    private readonly List<Control> _body1 = new();
    private readonly List<Control> _body2 = new();
    private readonly List<Control> _body3 = new();

    private Picker _codecPicker, _accelPicker, _qualityPicker, _rangePicker, _hdrPicker, _bitratePicker, _audioPicker, _formatPicker;
    private Label _summaryLabel;

    private Label _statusLabel, _tipLabel;
    private GradientProgress _progress;
    private ModernButton _startBtn, _cancelBtn, _openBtn, _editBtn, _audioBtn, _audioConvBtn, _cutBtn;
    private List<ClipSegment> _clips = new();

    private NotifyIcon _tray;
    private Panel _root;
    private bool _realExit;
    private bool _toTray;

    private static readonly double[] RangeValues = { 0, 3, 5, 10, 30 };
    private const int RangeCustomIndex = 5;
    private double _customStart = 0, _customEnd = 0;
    private int _lastPresetIndex = 0;

    // ---- 画面剪辑面板状态 ----
    private int _rotIdx = 0;            // 0/90/180/270
    private bool _flipH, _flipV, _reverse;
    private int _cropPct = 100;         // 100=不裁剪；60~98
    private int _speedPct = 100;       // 50~200

    // ---- 字幕 / 水印状态 ----
    private string _subtitleText = "";
    private int _subtitleSize = 24;
    private int _subtitleColor = 0;   // 白/黄/青/绿/红/黑
    private int _subtitlePos = 3;     // 0左上 1右上 2居中 3左下 4右下
    private string _watermarkPath = "";
    private int _watermarkScalePct = 20;
    private int _watermarkPos = 1;
    private int _watermarkOpacity = 85;

    private static readonly string[] SubColorLabels = { "白色", "黄色", "青色", "绿色", "红色", "黑色" };
    private static readonly string[] SubColorNames = { "white", "yellow", "cyan", "green", "red", "black" };
    private static readonly string[] PosLabels = { "左上", "右上", "居中", "左下", "右下" };

    private static string SubColorName(int idx) =>
        idx >= 0 && idx < SubColorNames.Length ? SubColorNames[idx] : "white";

    private static OutFormat FormatFromIndex(int idx) => idx switch
    {
        1 => OutFormat.Mkv,
        2 => OutFormat.Mov,
        3 => OutFormat.Webm,
        4 => OutFormat.Gif,
        5 => OutFormat.Mp3,
        6 => OutFormat.Avi,
        _ => OutFormat.Mp4
    };

    // ---- 音频手动调节状态 ----
    private int _audioPreset = 0;
    private int _audioVolume = 50;       // 50=0dB
    private int _audioDen = 0;
    private int _audioBass = 50;
    private int _audioTreble = 50;
    private int _audioComp = 0;
    private int _audioLoud = 50;
    private static readonly int[] BitrateValues = { 0, 10000, 20000, 30000, 50000, 80000, 100000, 150000, 200000, 240000 };

    public MainForm()
    {
        Text = AppTitleVersion;
        ClientSize = new Size(1250, 706);
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.F(9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        DoubleBuffered = true;
        KeyPreview = true;
        AllowDrop = true;

        try
        {
            using var s = GetResourceStream("app.ico");
            if (s != null) Icon = new Icon(s);
        }
        catch { }

        BuildUi();
        WireEvents();
        InitTray();
        LoadSettings();
        EnableDropRecursive(this);

        _engineTask = Task.Run(InitEngine);
        SetStatus("正在准备处理引擎（首次启动约需几秒）…", Theme.SubText);
        UpdateAllUi();
        SetInputsEnabled(true);
        _startBtn.Enabled = false;
    }

    private static Stream GetResourceStream(string name)
    {
        return Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
    }

    private EngineState InitEngine()
    {
        try
        {
            string ff = FfmpegService.EnsureFfmpeg();
            var st = new EngineState { Ffmpeg = ff };
            string[] probes = { "h264_qsv", "h264_nvenc", "h264_amf" };

            // 探测一次要连开三个 ffmpeg 进程，低配机器上就是好几秒。
            // 引擎文件没换过就直接用上次的结果，启动立刻「就绪」。
            var cached = FfmpegService.LoadHwCache(ff);
            if (cached != null)
            {
                foreach (var e in cached) st.Available.Add(e);
            }
            else
            {
                // 三个编码器并行试，别一个一个排队等
                var tasks = new Task<bool>[probes.Length];
                for (int i = 0; i < probes.Length; i++) tasks[i] = FfmpegService.ProbeEncoderAsync(ff, probes[i]);
                try { Task.WaitAll(tasks, 20000); } catch { }
                for (int i = 0; i < probes.Length; i++)
                {
                    try
                    {
                        if (tasks[i].IsCompletedSuccessfully && tasks[i].Result) st.Available.Add(probes[i]);
                    }
                    catch { }
                }
                FfmpegService.SaveHwCache(ff, st.Available);
            }

            st.Qsv = st.Available.Contains("h264_qsv");
            return st;
        }
        catch (Exception ex)
        {
            return new EngineState { Error = ex.Message };
        }
    }

    private async Task<EngineState> GetEngineAsync()
    {
        var st = await _engineTask;
        if (!string.IsNullOrEmpty(st.Error))
        {
            _engineTask = Task.Run(InitEngine);
            st = await _engineTask;
            if (!string.IsNullOrEmpty(st.Error))
                throw new InvalidOperationException("处理引擎初始化失败：" + st.Error);
        }
        _ffmpegPath = st.Ffmpeg;
        _qsvAvailable = st.Qsv;
        _availableHw = st.Available;
        _ready = true;
        return st;
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var st = await _engineTask;
            if (!string.IsNullOrEmpty(st.Error))
            {
                SetStatus("处理引擎初始化失败：" + st.Error, Theme.Danger);
                return;
            }
            _ffmpegPath = st.Ffmpeg;
            _qsvAvailable = st.Qsv;
            _ready = true;
            if (!_processing)
            {
                SetStatus(_info == null ? "就绪 · 选择视频后点击「开始处理」" : "就绪 · 点击「开始处理」", Theme.SubText);
                _startBtn.Enabled = _info != null;
            }
        }
        catch (Exception ex)
        {
            SetStatus("处理引擎初始化失败：" + ex.Message, Theme.Danger);
        }

        if (_autoUpdateCheck) _ = StartupUpdateCheckAsync();
    }

    // ------------------------------------------------------- 自动更新（Gitee / GitHub / 手动下载页）

    /// <summary>启动时自动查一次：有新版本就直接问要不要更新（不再只闷声写在状态栏）。</summary>
    private async Task StartupUpdateCheckAsync()
    {
        try
        {
            var info = await Updater.CheckAsync(AppVersion.Text, CancellationToken.None);
            if (info == null || IsDisposed) return;
            if (_processing || _updateBusy) return;
            SetStatus($"发现新版本 {info.Tag} · 打开「关于」点「检查更新」升级", Theme.Accent);

            await Task.Delay(600).ConfigureAwait(true);
            if (IsDisposed || _processing || _updateBusy) return;

            // 增量更新已撤掉（老是失败）：一律下载完整安装包 / 便携包更新
            string flow = info.IsPortable
                ? "直接替换你现在这个 exe，路径和免安装形态都不变"
                : (Updater.IsInstalledVersion()
                    ? "下载安装包并静默安装，装完自动打开新版"
                    : "自动装成安装版（装到用户目录，桌面这个 exe 不会变）");

            var r = MessageBox.Show(this,
                $"发现新版本 {info.Tag}（当前 v{AppVersion.Text}）。\n\n更新后会{flow}。\n\n现在更新吗？",
                "发现新版本", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);

            if (r == DialogResult.Yes) await CheckUpdateInteractiveAsync(info);
        }
        catch
        {
            // 启动检查失败不打扰用户（离线、没网、仓库没配好）
        }
    }

    private async Task CheckUpdateInteractiveAsync(UpdateInfo prechecked = null)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        string downloaded = null;
        try
        {
            SetStatus("正在检查更新…", Theme.SubText);
            var info = prechecked ?? await Updater.CheckAsync(AppVersion.Text, CancellationToken.None);
            if (info == null)
            {
                SetStatus("已是最新版本 v" + AppVersion.Text, Theme.SubText);
                MessageBox.Show(this, $"当前已是最新版本（v{AppVersion.Text}）。", "检查更新",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_processing)
            {
                MessageBox.Show(this, "正在处理视频，先等任务结束再更新，不然会打断。", "提示");
                SetStatus("就绪", Theme.SubText);
                return;
            }

            bool installed = Updater.IsInstalledVersion();
            string sizeText = info.Size > 0 ? $"{(info.Size / 1048576.0):F1} MB" : "未知大小";
            string notes = Updater.Truncate(info.Notes ?? "", 600);
            string flowText = info.IsPortable
                ? "将下载便携包，解出新版直接替换你现在这个 exe（免安装形态不变）。"
                : (installed
                    ? "将下载安装包并静默安装，完成后自动打开新版。"
                    : "你现在用的是免安装版，这个版本只提供安装包：会自动装成安装版（装到用户目录），桌面这个 exe 不会变。");
            string msg = $"发现新版本 {info.Tag}（当前 v{AppVersion.Text}）\n\n" +
                         (string.IsNullOrWhiteSpace(notes) ? "" : notes + "\n\n") +
                         $"文件：{info.AssetName}\n大小：{sizeText}\n\n" +
                         flowText +
                         "\n现在更新吗？";

            // 启动检查时已经问过一次「现在更新吗」，这里不再弹第二遍确认框
            if (prechecked == null && MessageBox.Show(this, msg, "发现新版本", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                SetStatus("已取消更新", Theme.SubText);
                return;
            }

            using var cts = new CancellationTokenSource();

            downloaded = await Updater.DownloadAsync(info, (got, total) =>
            {
                PostUi(() =>
                {
                    if (total > 0)
                        SetStatus($"正在下载更新 {got * 100 / total}%（{got / 1048576.0:F1}/{total / 1048576.0:F1} MB）", Theme.SubText);
                    else
                        SetStatus($"正在下载更新 {got / 1048576.0:F1} MB", Theme.SubText);
                });
            }, cts.Token);

            if (info.IsPortable)
            {
                // 免安装版（也兼容任何形态）：解出新 exe，直接覆盖自身，路径和形态都不变
                SetStatus("下载完成，正在解出新版程序…", Theme.SubText);
                string newExe = await Updater.UnpackFromPackAsync(downloaded, info, cts.Token);
                SetStatus("解好了，正在重启完成更新…", Theme.SubText);
                Updater.ApplyAndRestart(newExe);
                _realExit = true;
                Application.Exit();
            }
            else if (info.IsInstaller)
            {
                SetStatus("下载完成，正在安装…", Theme.SubText);
                Updater.RunInstaller(downloaded);
                MessageBox.Show(this, "安装包已就绪，程序会关闭并在后台完成安装，装完自动打开新版。", "更新中",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                _realExit = true;
                Application.Exit();
            }
            else
            {
                SetStatus("下载完成，正在重启完成更新…", Theme.SubText);
                Updater.ApplyAndRestart(downloaded);
                _realExit = true;
                Application.Exit();
            }
        }
        catch (Exception ex)
        {
            SetStatus("更新失败", Theme.Danger);
            string msg = "更新失败：\n" + ex.Message;
            if (!string.IsNullOrWhiteSpace(Updater.DownloadPage))
            {
                msg += "\n\n要不要打开网盘备用文件夹手动下载？（密码 4K）";
                var r = MessageBox.Show(this, msg, "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r == DialogResult.Yes)
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updater.DownloadPage) { UseShellExecute = true }); }
                    catch { }
                }
            }
            else
            {
                MessageBox.Show(this, msg, "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
        finally
        {
            _updateBusy = false;
        }
    }

    private void ShowUpdateSettingsDialog()
    {
        using var dlg = new Form
        {
            Text = "更新设置",
            ClientSize = new Size(470, 312),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Theme.Bg,
            ForeColor = Theme.Text,
            Font = Font
        };

        Lbl(dlg, "更新源", 20, 24, 76, 22, 9f, false, Theme.SubText);
        var kindPicker = new Picker { Location = new Point(100, 22), Size = new Size(200, 30) };
        kindPicker.SetItems(new[] { "Gitee（国内首选）", "GitHub 镜像（暂停，仍走 Gitee）", "关闭自动更新" });
        kindPicker.SelectedIndex = Updater.Kind switch
        {
            UpdateKind.Gitee => 0,
            UpdateKind.GitHub => 1,
            _ => 2
        };
        dlg.Controls.Add(kindPicker);

        Lbl(dlg, "仓库", 20, 72, 76, 22, 9f, false, Theme.SubText);
        var repoBox = new TextBox
        {
            Location = new Point(100, 70),
            Size = new Size(340, 28),
            Text = Updater.Repo,
            BorderStyle = BorderStyle.FixedSingle
        };
        dlg.Controls.Add(repoBox);
        Lbl(dlg, "填「用户名/仓库名」，例如 xiaodouya/VideoStudio", 100, 100, 340, 20, 8f, false, Theme.SubText);

        Lbl(dlg, "下载页", 20, 132, 76, 22, 9f, false, Theme.SubText);
        var pageBox = new TextBox
        {
            Location = new Point(100, 130),
            Size = new Size(340, 28),
            Text = Updater.DownloadPage,
            BorderStyle = BorderStyle.FixedSingle
        };
        dlg.Controls.Add(pageBox);
        Lbl(dlg, "可选：蓝奏云等手动下载页，更新失败时提示这个地址", 100, 160, 350, 20, 8f, false, Theme.SubText);

        var autoTgl = new ToggleSwitch { Location = new Point(20, 196), Size = new Size(46, 24), Checked = _autoUpdateCheck };
        dlg.Controls.Add(autoTgl);
        Lbl(dlg, "启动时自动检查更新（发现新版会弹窗问你要不要更新）", 78, 196, 370, 24, 8.6f, false, Theme.Text);

        var okBtn = new ModernButton
        {
            Text = "保存",
            Location = new Point(268, 258),
            Size = new Size(88, 30),
            Kind = ModernButton.ButtonKind.Primary
        };
        var cancelBtn = new ModernButton
        {
            Text = "取消",
            Location = new Point(364, 258),
            Size = new Size(88, 30),
            Kind = ModernButton.ButtonKind.Secondary
        };
        dlg.Controls.Add(okBtn);
        dlg.Controls.Add(cancelBtn);

        cancelBtn.Click += (s, e) => dlg.Close();
        okBtn.Click += (s, e) =>
        {
            Updater.Kind = kindPicker.SelectedIndex switch
            {
                0 => UpdateKind.Gitee,
                1 => UpdateKind.GitHub,
                _ => UpdateKind.None
            };
            Updater.Repo = repoBox.Text.Trim().Trim('/');
            Updater.DownloadPage = pageBox.Text.Trim();
            _autoUpdateCheck = autoTgl.Checked;
            SaveSettings();
            dlg.Close();
        };
        dlg.ShowDialog(this);
    }

    // ------------------------------------------------------------------ UI

    private Label Lbl(Control parent, string text, int x, int y, int w, int h, float size, bool bold, Color color,
        ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var lb = new Label
        {
            Text = text,
            AutoSize = false,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Theme.F(size, bold),
            ForeColor = color,
            BackColor = parent.BackColor,
            TextAlign = align,
            UseMnemonic = false,
            AutoEllipsis = false
        };
        parent.Controls.Add(lb);
        return lb;
    }

    private Label CardLabel(RoundedPanel card, List<Control> body, string text, int x, int y, int w, int h,
        float size, bool bold, Color color, ContentAlignment align = ContentAlignment.MiddleLeft)
    {
        var lb = Lbl(card, text, x, y, w, h, size, bold, color, align);
        lb.Tag = color;
        body.Add(lb);
        return lb;
    }

    private RoundedPanel MakeCard(int x, IconBadge.BadgeKind kind, string title, string subtitle, Color accent,
        out ToggleSwitch toggle, out List<Control> body)
    {
        var card = new RoundedPanel { Location = new Point(x, 210), Size = new Size(395, 286) };
        _root.Controls.Add(card);

        var badge = new IconBadge { Kind = kind, Location = new Point(16, 14), Size = new Size(34, 34) };
        card.Controls.Add(badge);

        var lbTitle = Lbl(card, title, 60, 10, 260, 26, 12f, true, Theme.Text);
        var lbSub = Lbl(card, subtitle, 61, 35, 318, 18, 8f, false, Theme.SubText);
        var line = new Panel { Location = new Point(16, 58), Size = new Size(363, 1), BackColor = Theme.Line };
        card.Controls.Add(line);

        toggle = new ToggleSwitch
        {
            Location = new Point(333, 19),
            Size = new Size(46, 24),
            OnColor = accent,
            Checked = true
        };
        card.Controls.Add(toggle);

        body = new List<Control>();
        return card;
    }

    private void BuildUi()
    {
        _root = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
        Controls.Add(_root);

        // Header
        var logo = new PictureBox
        {
            Location = new Point(20, 12),
            Size = new Size(42, 42),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Theme.Bg
        };
        try
        {
            using var s = GetResourceStream("app.png");
            if (s != null)
            {
                using var tmp = Image.FromStream(s);
                logo.Image = new Bitmap(tmp, new Size(126, 126));
            }
        }
        catch { }
        _root.Controls.Add(logo);

        Lbl(_root, AppTitleVersion, 70, 7, 500, 32, 17f, true, Theme.Text);
        Lbl(_root, "动态模糊 · 4K 超清重制 · 120 帧超分插帧 · HDR 高动态 · 全部在本地处理", 71, 38, 760, 20, 8.6f, false, Theme.SubText);
        var badge = new HeaderBadge
        {
            Text = "100% 本地处理 · 视频不上传",
            Location = new Point(1032, 18),
            Size = new Size(198, 28)
        };
        _root.Controls.Add(badge);

        var authorBtn = new ModernButton
        {
            Text = "作者主页 · B站",
            Location = new Point(836, 18),
            Size = new Size(144, 28),
            Kind = ModernButton.ButtonKind.Primary,
            Font = Theme.F(9f, true)
        };
        authorBtn.Click += (s, e) =>
        {
            try { Process.Start(new ProcessStartInfo("https://space.bilibili.com/3546930781096213") { UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, "无法打开主页：\n" + ex.Message, "提示"); }
        };
        _root.Controls.Add(authorBtn);

        _settingsBtn = new ModernButton
        {
            Text = "⚙",
            Location = new Point(986, 18),
            Size = new Size(36, 28),
            Kind = ModernButton.ButtonKind.Secondary,
            Font = Theme.F(11f, true)
        };
        _settingsBtn.Click += (s, e) => OpenSettingsDialog();
        _root.Controls.Add(_settingsBtn);

        // Input card
        var inputCard = new RoundedPanel { Location = new Point(20, 66), Size = new Size(1210, 132) };
        _root.Controls.Add(inputCard);

        _preview = new PreviewBox { Location = new Point(14, 15), Size = new Size(176, 102) };
        inputCard.Controls.Add(_preview);

        _fileNameLabel = Lbl(inputCard, "把视频拖到这里，或点击左侧选择文件", 208, 10, 720, 28, 11.5f, true, Theme.Text);
        _fileNameLabel.AutoEllipsis = true;
        _infoLabel = Lbl(inputCard, "支持 MP4 / MOV / MKV / AVI / WEBM 等常见格式", 208, 42, 720, 24, 9f, false, Theme.SubText);
        _infoLabel.AutoEllipsis = true;

        _browseBtn = new ModernButton
        {
            Text = "选择视频",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(966, 10),
            Size = new Size(116, 34),
            Font = Theme.F(9f, true)
        };
        inputCard.Controls.Add(_browseBtn);

        _onlineBtn = new ModernButton
        {
            Text = "在线下载",
            Kind = ModernButton.ButtonKind.Primary,
            Location = new Point(1090, 10),
            Size = new Size(104, 34),
            Font = Theme.F(9f, true)
        };
        inputCard.Controls.Add(_onlineBtn);

        Lbl(inputCard, "输出到", 208, 86, 52, 30, 8.6f, false, Theme.SubText);
        _outDirBox = new TextBox
        {
            Location = new Point(262, 87),
            Size = new Size(400, 28),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 18, 27),
            ForeColor = Theme.Text,
            Font = Theme.F(9.2f)
        };
        inputCard.Controls.Add(_outDirBox);
        _outDirBtn = new ModernButton
        {
            Text = "浏览…",
            Location = new Point(668, 85),
            Size = new Size(74, 32)
        };
        inputCard.Controls.Add(_outDirBtn);

        // 自定义输出文件名：留空则按参数自动命名
        Lbl(inputCard, "文件名", 752, 86, 52, 30, 8.6f, false, Theme.SubText);
        _outNameBox = new TextBox
        {
            Location = new Point(806, 87),
            Size = new Size(306, 28),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 18, 27),
            ForeColor = Theme.Text,
            Font = Theme.F(9.2f),
            PlaceholderText = "留空 = 自动命名"
        };
        inputCard.Controls.Add(_outNameBox);
        ToolTip tt = new ToolTip();
        tt.SetToolTip(_outNameBox, "自定义成片文件名，可只写名字（自动补扩展名），也可写完整名字如 我的作品.mp4");

        // ---------------- Card 1: motion blur
        _card1 = MakeCard(20, IconBadge.BadgeKind.Blur, "动态模糊", "时间混合 / 方向模糊", Theme.Accent, out _tglBlur, out var b1);
        _body1.AddRange(b1);

        CardLabel(_card1, _body1, "模式", 16, 73, 44, 26, 8.6f, false, Theme.SubText);
        _blurMode = new Picker { Location = new Point(66, 70), Size = new Size(313, 30) };
        _blurMode.SetItems(new[] { "运动拖影 · 真实时间混合", "方向模糊 · 速度感" });
        _card1.Controls.Add(_blurMode);
        _body1.Add(_blurMode);

        CardLabel(_card1, _body1, "强度", 16, 111, 44, 26, 8.6f, false, Theme.SubText);
        _blurSlider = new AccentSlider { Location = new Point(62, 110), Size = new Size(250, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 100, Value = 60 };
        _card1.Controls.Add(_blurSlider);
        _body1.Add(_blurSlider);
        _blurVal = CardLabel(_card1, _body1, "60%", 314, 111, 65, 26, 9f, true, Theme.Accent, ContentAlignment.MiddleRight);

        _blurAngleLabel = CardLabel(_card1, _body1, "方向", 16, 149, 44, 26, 8.6f, false, Theme.SubText);
        _angleSlider = new AccentSlider { Location = new Point(62, 148), Size = new Size(250, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 180, Value = 0 };
        _card1.Controls.Add(_angleSlider);
        _body1.Add(_angleSlider);
        _angleVal = CardLabel(_card1, _body1, "0° 水平", 306, 149, 73, 26, 9f, true, Theme.Accent, ContentAlignment.MiddleRight);

        _blurHint = CardLabel(_card1, _body1, "", 16, 188, 363, 88, 8.1f, false, Theme.SubText);

        // ---------------- Card 2: 4K upscale
        Color violetText = Color.FromArgb(190, 172, 255);
        _card2 = MakeCard(427, IconBadge.BadgeKind.Upscale, "4K 超清重制", "放大更清楚；清晰度越高越锐，太高会出白边", Theme.Violet, out _tglUpscale, out var b2);
        _body2.AddRange(b2);

        CardLabel(_card2, _body2, "放大到", 16, 73, 44, 26, 8.6f, false, Theme.SubText);
        _sizePicker = new Picker { Location = new Point(66, 70), Size = new Size(313, 30) };
        _sizePicker.SetItems(new[]
        {
            "8K · 7680×4320（极慢，自动用 H.265）",
            "4K UHD · 3840×2160",
            "2K · 2560×1440",
            "1080P · 1920×1080"
        });
        _sizePicker.SelectedIndex = 1;
        _card2.Controls.Add(_sizePicker);
        _body2.Add(_sizePicker);

        CardLabel(_card2, _body2, "清晰度", 16, 111, 44, 26, 8.6f, false, Theme.SubText);
        _sharpSlider = new AccentSlider { Location = new Point(62, 110), Size = new Size(250, 28), AccentColor = Theme.Violet, Minimum = 0, Maximum = 100, Value = 55 };
        _card2.Controls.Add(_sharpSlider);
        _body2.Add(_sharpSlider);
        _sharpVal = CardLabel(_card2, _body2, "55", 314, 111, 65, 26, 9f, true, violetText, ContentAlignment.MiddleRight);

        _canvasLabel = CardLabel(_card2, _body2, "输出画布：选择视频后显示", 16, 148, 363, 28, 8.8f, true, violetText, ContentAlignment.MiddleLeft);
        _upscaleHint = CardLabel(_card2, _body2,
            "高精度 Lanczos 重采样 + CAS 自适应锐化（非 AI 生成）。竖屏自动输出 2160×3840；非 16:9 画面保持比例并补黑边。源视频已达标时只做锐化。",
            16, 188, 363, 88, 8.1f, false, Theme.SubText);

        // ---------------- Card 3: 120 fps interpolation
        Color skyText = Color.FromArgb(125, 211, 252);
        _card3 = MakeCard(835, IconBadge.BadgeKind.Fps, "高帧率超分", "运动补偿插帧 · 最高 360 fps（8K 极慢）", Color.FromArgb(14, 165, 233), out _tglFps, out var b3);
        _body3.AddRange(b3);

        CardLabel(_card3, _body3, "帧率", 16, 73, 44, 26, 8.6f, false, Theme.SubText);
        _fpsPicker = new Picker { Location = new Point(66, 70), Size = new Size(313, 30) };
        _fpsPicker.SetItems(FpsItems());
        _fpsPicker.SelectedIndex = 2;
        _card3.Controls.Add(_fpsPicker);
        _body3.Add(_fpsPicker);

        CardLabel(_card3, _body3, "质量", 16, 111, 44, 26, 8.6f, false, Theme.SubText);
        _fpsQualityPicker = new Picker { Location = new Point(66, 108), Size = new Size(313, 30) };
        _fpsQualityPicker.SetItems(new[] { "标准 · 不重影（慢）", "高精 · 最顺（更慢）", "极速 · 最快（会重影）" });
        _fpsQualityPicker.SelectedIndex = 2;
        _card3.Controls.Add(_fpsQualityPicker);
        _body3.Add(_fpsQualityPicker);

        _fpsInfoLabel = CardLabel(_card3, _body3, "选择视频后显示帧率变化", 16, 148, 363, 28, 8.8f, true, skyText, ContentAlignment.MiddleLeft);
        _fpsHint = CardLabel(_card3, _body3,
            FpsHintBase,
            16, 188, 363, 88, 8.1f, false, Theme.SubText);

        // ---------------- Export settings（两行：编码/HDR/范围 + 码率/音频）
        var exportCard = new RoundedPanel { Location = new Point(20, 506), Size = new Size(1210, 102) };
        _root.Controls.Add(exportCard);

        Lbl(exportCard, "编码格式", 18, 4, 150, 16, 8f, false, Theme.SubText);
        _codecPicker = new Picker { Location = new Point(18, 20), Size = new Size(150, 30) };
        _codecPicker.SetItems(new[] { "H.264 · 哪都能播（稳）", "H.265 · 一样清、文件更小" });
        exportCard.Controls.Add(_codecPicker);

        Lbl(exportCard, "编码加速", 174, 4, 150, 16, 8f, false, Theme.SubText);
        _accelPicker = new Picker { Location = new Point(174, 20), Size = new Size(176, 30) };
        _accelPicker.SetItems(new[] { "自动 · 有显卡就用显卡", "只用 CPU · 不碰显卡", "Intel 核显", "NVIDIA 显卡（N卡）", "AMD 显卡（A卡）" });
        exportCard.Controls.Add(_accelPicker);

        Lbl(exportCard, "编码画质", 356, 4, 150, 16, 8f, false, Theme.SubText);
        _qualityPicker = new Picker { Location = new Point(356, 20), Size = new Size(136, 30) };
        _qualityPicker.SetItems(new[] { "高画质（推荐）", "均衡（更快更小）", "极致（体积最大）" });
        exportCard.Controls.Add(_qualityPicker);

        Lbl(exportCard, "HDR 效果", 498, 4, 150, 16, 8f, false, Theme.SubText);
        _hdrPicker = new Picker { Location = new Point(498, 20), Size = new Size(188, 30) };
        _hdrPicker.SetItems(new[] { "关闭 · 普通画面", "颜色更艳（推荐）", "更艳更亮（强效）", "真 HDR · B站HDR用（慢）" });
        _hdrPicker.SelectedIndex = 1;
        exportCard.Controls.Add(_hdrPicker);

        Lbl(exportCard, "处理范围", 692, 4, 150, 16, 8f, false, Theme.SubText);
        _rangePicker = new Picker { Location = new Point(692, 20), Size = new Size(156, 30) };
        _rangePicker.SetItems(new[] { "完整视频", "仅前 3 秒（快速测试）", "仅前 5 秒（试效果）", "仅前 10 秒（试效果）", "仅前 30 秒（试效果）", "自定义片段（起止时间）" });
        _rangePicker.SelectedIndex = 1;
        exportCard.Controls.Add(_rangePicker);

        _summaryLabel = Lbl(exportCard, "输出：等待选择视频", 854, 24, 356, 34, 8.5f, false, TextColorSummary, ContentAlignment.MiddleRight);
        _summaryLabel.AutoEllipsis = true;

        Lbl(exportCard, "视频码率", 18, 52, 150, 16, 8f, false, Theme.SubText);
        _bitratePicker = new Picker { Location = new Point(18, 68), Size = new Size(220, 30) };
        _bitratePicker.SetItems(new[] { "自动 · 按规格（推荐）", "10 Mbps · 文件小", "20 Mbps · 一般", "30 Mbps · 清楚点", "50 Mbps · 很清", "80 Mbps · 特别清", "100 Mbps · 超清", "150 Mbps · 极高", "200 Mbps · 顶配", "240 Mbps · 极限（B站上限）" });
        exportCard.Controls.Add(_bitratePicker);

        Lbl(exportCard, "音频超分", 252, 52, 150, 16, 8f, false, Theme.SubText);
        _audioPicker = new Picker { Location = new Point(252, 68), Size = new Size(286, 30) };
        _audioPicker.SetItems(new[] { "关闭 · 原声不动", "声音变清（320k）", "无损 96k（不压缩、文件大）", "无损 192k（最高、更大）", "母带精修（去噪+变响）", "手动 · 自己拉滑块", "杜比 5.1（B站用·本地听会怪）" });
        _audioPicker.SelectedIndex = 0;
        exportCard.Controls.Add(_audioPicker);

        Lbl(exportCard, "输出格式", 700, 52, 150, 16, 8f, false, Theme.SubText);
        _formatPicker = new Picker { Location = new Point(700, 68), Size = new Size(150, 30) };
        _formatPicker.SetItems(new[] { "MP4 · 哪都能播", "MKV · 大文件用", "MOV · 苹果用", "WebM · 网页用", "GIF · 动图", "MP3 · 只要声音", "AVI · 老机器用" });
        exportCard.Controls.Add(_formatPicker);

        _editBtn = new ModernButton
        {
            Text = "画面剪辑",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(838, 68),
            Size = new Size(88, 30),
            Font = Theme.F(9f, true)
        };
        exportCard.Controls.Add(_editBtn);

        _audioBtn = new ModernButton
        {
            Text = "音频调节",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(930, 68),
            Size = new Size(88, 30),
            Font = Theme.F(9f, true)
        };
        exportCard.Controls.Add(_audioBtn);

        _audioConvBtn = new ModernButton
        {
            Text = "音频转换",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(1022, 68),
            Size = new Size(88, 30),
            Font = Theme.F(9f, true)
        };
        exportCard.Controls.Add(_audioConvBtn);

        _cutBtn = new ModernButton
        {
            Text = "剪辑片段",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(1114, 68),
            Size = new Size(88, 30),
            Font = Theme.F(9f, true)
        };
        exportCard.Controls.Add(_cutBtn);

        Lbl(exportCard, "黑白风格", 550, 52, 140, 16, 8f, false, Theme.SubText);
        _grayPicker = new Picker { Location = new Point(550, 68), Size = new Size(140, 30) };
        _grayPicker.SetItems(new[] { "不处理 · 原色", "黑白 · 普通", "黑白 · 淡一点", "黑白 · 黑得狠", "黑白 · 最浓", "黑白 · 老电影", "老照片 · 发黄" });
        _grayPicker.SelectedIndex = 0;
        _grayPicker.SelectedIndexChanged += (s, e) => UpdateSummary();
        exportCard.Controls.Add(_grayPicker);

        // ---------------- Bottom action bar
        _statusLabel = Lbl(_root, "就绪", 20, 612, 900, 22, 9.6f, false, Theme.SubText);
        _progress = new GradientProgress { Location = new Point(20, 638), Size = new Size(900, 10) };
        _root.Controls.Add(_progress);
        _tipLabel = Lbl(_root, DefaultTip, 20, 654, 900, 18, 7.9f, false, Theme.Muted);
        _tipLabel.AutoEllipsis = true;

        _openBtn = new ModernButton
        {
            Text = "打开文件夹",
            Location = new Point(948, 612),
            Size = new Size(100, 44),
            Visible = false
        };
        _root.Controls.Add(_openBtn);

        _cancelBtn = new ModernButton
        {
            Text = "取消",
            Location = new Point(958, 612),
            Size = new Size(90, 44),
            Visible = false
        };
        _root.Controls.Add(_cancelBtn);

        _startBtn = new ModernButton
        {
            Text = "开始处理",
            Kind = ModernButton.ButtonKind.Primary,
            Location = new Point(1060, 612),
            Size = new Size(170, 44),
            Font = Theme.F(11f, true)
        };
        _root.Controls.Add(_startBtn);
    }

    private static readonly Color TextColorSummary = Color.FromArgb(188, 208, 230);

    private void WireEvents()
    {
        _preview.BrowseRequested += (s, e) => PickVideo();
        _browseBtn.Click += (s, e) => PickVideo();
        _onlineBtn.Click += async (s, e) => await OpenOnlineDialogAsync();
        _outDirBtn.Click += (s, e) => PickFolder();
        _editBtn.Click += (s, e) => OpenEditDialog();
        _audioBtn.Click += (s, e) => OpenAudioDialog();
        _audioConvBtn.Click += async (s, e) => await OpenAudioConvertDialogAsync();
        _cutBtn.Click += (s, e) => OpenCutDialog();

        _tglBlur.CheckedChanged += (s, e) => { ApplyCardEnabled(_body1, _tglBlur.Checked && !_processing); UpdateBlurLabels(); UpdateSummary(); };
        _tglUpscale.CheckedChanged += (s, e) => { ApplyCardEnabled(_body2, _tglUpscale.Checked && !_processing); UpdateCanvasLabel(); UpdateSummary(); };
        _tglFps.CheckedChanged += (s, e) => { ApplyCardEnabled(_body3, _tglFps.Checked && !_processing); UpdateFpsInfo(); UpdateSummary(); };

        _blurMode.SelectedIndexChanged += (s, e) => { UpdateBlurUi(); };
        _blurSlider.ValueChanged += (s, e) => UpdateBlurLabels();
        _angleSlider.ValueChanged += (s, e) => UpdateBlurLabels();
        _sharpSlider.ValueChanged += (s, e) => UpdateSharpLabel();
        _sizePicker.SelectedIndexChanged += (s, e) =>
        {
            // 8K 只有 H.265 撑得住（H.264 的 level 上限到 4K），选了就自动切过去，不让人白跑一趟
            // （读设置还原界面时不要自动改，不然会把用户存好的编码格式冲掉）
            if (_sizePicker.SelectedIndex == 0 && _codecPicker != null && _codecPicker.SelectedIndex == 0 && !_loadingSettings)
            {
                _codecPicker.SelectedIndex = 1;
                _tipLabel.Text = "8K 必须用 H.265，已经自动把编码格式切过去了（H.264 最大只到 4K）";
            }
            UpdateCanvasLabel(); UpdateBlurLabels(); UpdateSummary();
        };
        _fpsPicker.SelectedIndexChanged += (s, e) =>
        {
            if (_fpsPicker.SelectedIndex == FpsCustomIndex && !_suppressFpsDialog && !_loadingSettings) OpenCustomFpsDialog();
            UpdateFpsInfo(); UpdateSummary();
        };
        _fpsQualityPicker.SelectedIndexChanged += (s, e) => { UpdateFpsInfo(); UpdateSummary(); };
        _codecPicker.SelectedIndexChanged += (s, e) => UpdateSummary();
        _accelPicker.SelectedIndexChanged += (s, e) => UpdateSummary();
        _rangePicker.SelectedIndexChanged += (s, e) =>
        {
            if (!_loadingSettings && IsCustomRange) OpenCustomRangeDialog();
            else _lastPresetIndex = _rangePicker.SelectedIndex;
            UpdateSummary();
        };
        _hdrPicker.SelectedIndexChanged += (s, e) => UpdateHdrUi();
        _bitratePicker.SelectedIndexChanged += (s, e) => UpdateSummary();
        _audioPicker.SelectedIndexChanged += (s, e) => UpdateSummary();

        _startBtn.Click += async (s, e) => await StartProcessingAsync();
        _cancelBtn.Click += (s, e) =>
        {
            if (!_processing) return;
            _cancelBtn.Enabled = false;
            _statusLabel.ForeColor = Theme.Warn;
            _statusLabel.Text = "正在取消，请稍候…";
            try { _cts?.Cancel(); } catch { }
        };
        _openBtn.Click += (s, e) => OpenOutputFolder();
    }

    private void UpdateAllUi()
    {
        ApplyCardEnabled(_body1, _tglBlur.Checked);
        ApplyCardEnabled(_body2, _tglUpscale.Checked);
        ApplyCardEnabled(_body3, _tglFps.Checked);
        UpdateBlurUi();
        UpdateSharpLabel();
        UpdateCanvasLabel();
        UpdateFpsInfo();
        UpdateSummary();
    }

    private void ApplyCardEnabled(List<Control> body, bool on)
    {
        foreach (var c in body)
        {
            c.Enabled = on;
            if (c is Label lb && lb.Tag is Color col)
            {
                lb.ForeColor = on ? col : Theme.Disabled;
            }
        }
    }

    private void SetInputsEnabled(bool on)
    {
        _browseBtn.Enabled = on;
        _onlineBtn.Enabled = on;
        _outDirBox.Enabled = on;
        _outDirBtn.Enabled = on;
        _outNameBox.Enabled = on;
        _settingsBtn.Enabled = on;
        _editBtn.Enabled = on;
        _audioBtn.Enabled = on;
        _audioConvBtn.Enabled = on;
        _cutBtn.Enabled = on;
        _tglBlur.Enabled = on;
        _tglUpscale.Enabled = on;
        _tglFps.Enabled = on;
        _grayPicker.Enabled = on;
        _codecPicker.Enabled = on;
        _accelPicker.Enabled = on;
        _qualityPicker.Enabled = on;
        _rangePicker.Enabled = on;
        _hdrPicker.Enabled = on;
        _bitratePicker.Enabled = on;
        _audioPicker.Enabled = on;
        _formatPicker.Enabled = on;
        ApplyCardEnabled(_body1, on && _tglBlur.Checked);
        ApplyCardEnabled(_body2, on && _tglUpscale.Checked);
        ApplyCardEnabled(_body3, on && _tglFps.Checked);
        _preview.Enabled = on;
    }

    private const int FpsCustomIndex = 7;
    private const string FpsHintBase = "极速帧混合：相邻帧叠化，速度快、画面顺滑，快速运动有轻微重影。运动补偿：分析运动生成中间帧，最自然但很慢（720P 约 1 分钟/秒，1080P 更久）。";
    private int _customFps;            // 自定义帧率（0 = 还没设过）
    private bool _suppressFpsDialog;   // 重建下拉项 / 程序内部改选中时，不要弹自定义框
    private bool _loadingSettings;      // 读设置还原界面期间，不弹自定义帧率/片段框
    private bool _fpsWarnIgnored;      // 超显示器帧率的提醒已勾选「不再提醒」，之后只留黄字、不弹确认

    private string[] FpsItems()
    {
        string custom = _customFps > 0 ? $"自定义 · {_customFps} fps" : "自定义帧率…";
        return new[] { "60 fps", "90 fps", "120 fps", "144 fps", "165 fps", "185 fps", "240 fps", custom };
    }

    private int TargetFps
    {
        get
        {
            switch (_fpsPicker.SelectedIndex)
            {
                case 0: return 60;
                case 1: return 90;
                case 3: return 144;
                case 4: return 165;
                case 5: return 185;
                case 6: return 240;
                case FpsCustomIndex: return _customFps > 0 ? _customFps : 144;
                default: return 120;
            }
        }
    }

    /// <summary>主显示器当前刷新率（拿不到返回 0）。</summary>
    private static int DisplayRefreshHz()
    {
        try
        {
            var dm = new DEVMODE
            {
                dmDeviceName = "",
                dmFormName = "",
                dmSize = (short)Marshal.SizeOf<DEVMODE>()
            };
            if (EnumDisplaySettings(null, -1, ref dm) && dm.dmDisplayFrequency > 1 && dm.dmDisplayFrequency < 1000)
                return dm.dmDisplayFrequency;
        }
        catch { }
        return 0;
    }

    /// <summary>
    /// 帧率上限：默认 360。只有显示器刷新率本身更高、并且装了能硬编的独显，才放宽到显示器刷新率。
    /// </summary>
    private int MaxAllowedFps
    {
        get
        {
            int hz = DisplayRefreshHz();
            bool discrete = _availableHw != null &&
                            (_availableHw.Contains("h264_nvenc") || _availableHw.Contains("h264_amf"));
            if (discrete && hz > 360) return Math.Min(hz, 500);
            return 360;
        }
    }

    private void GetTargetSize(out int tw, out int th)
    {
        switch (_sizePicker.SelectedIndex)
        {
            case 0: tw = 7680; th = 4320; break;   // 8K
            case 2: tw = 2560; th = 1440; break;
            case 3: tw = 1920; th = 1080; break;
            default: tw = 3840; th = 2160; break;  // 4K
        }
    }

    private void OpenCustomFpsDialog()
    {
        if (_suppressFpsDialog) return;
        int cap = MaxAllowedFps;
        int hz = DisplayRefreshHz();   // 打开时重新检测一次，换过显示器也能对上
        int cur = _customFps > 0 ? _customFps : 144;
        if (cur > cap) cur = cap;

        using var dlg = new Form
        {
            Text = "自定义帧率",
            ClientSize = new Size(430, 268),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Font = Theme.F(9f),
            AutoScaleMode = AutoScaleMode.Dpi
        };

        Lbl(dlg, "想要多少帧？", 24, 18, 220, 24, 10f, true, Theme.Text);
        var box = new TextBox
        {
            Location = new Point(24, 46),
            Size = new Size(110, 30),
            Text = cur.ToString(),
            BorderStyle = BorderStyle.FixedSingle,
            Font = Theme.F(11f, true),
            TextAlign = HorizontalAlignment.Center
        };
        dlg.Controls.Add(box);
        Lbl(dlg, "fps", 140, 46, 50, 30, 10f, false, Theme.SubText);

        // 自动检测到的显示器刷新率，直接摆在最显眼的位置
        Lbl(dlg, hz > 0 ? $"自动检测：当前显示器是 {hz} Hz" : "自动检测：读不到显示器刷新率（远程桌面或虚拟机），按你自己判断填",
            24, 82, 382, 20, 9f, true, hz > 0 ? Theme.Text : Theme.SubText);

        string capNote = cap > 360
            ? $"上限 {cap} fps（检测到显示器 {hz}Hz + 独显，可以突破 360）"
            : "上限 360 fps。想再高，要有更高刷新率的显示器和能硬编的独显。";
        Lbl(dlg, capNote, 24, 106, 382, 34, 8.4f, false, Theme.SubText);

        var tip = Lbl(dlg, "", 24, 142, 382, 48, 8.4f, true, Theme.Danger);
        var okBtn = new ModernButton { Text = "确定", Location = new Point(206, 214), Size = new Size(96, 32), Kind = ModernButton.ButtonKind.Primary };
        var cancelBtn = new ModernButton { Text = "取消", Location = new Point(306, 214), Size = new Size(96, 32), Kind = ModernButton.ButtonKind.Secondary };
        dlg.Controls.Add(okBtn);
        dlg.Controls.Add(cancelBtn);
        dlg.AcceptButton = null;

        // 一边填一边检查：超显示器刷新率变黄的提醒，真不能填的才是红的
        Action validate = () =>
        {
            string t = box.Text.Trim();
            if (!int.TryParse(t, out int v) || v < 1)
            {
                tip.ForeColor = Theme.Danger;
                tip.Text = "请填 1 以上的数字";
                return;
            }
            if (v > cap)
            {
                tip.ForeColor = Theme.Danger;
                tip.Text = cap > 360 ? $"当前最多 {cap} fps" : "最多 360 fps，想更高要有更高刷新率的显示器 + 能硬编的独显";
                return;
            }
            if (hz > 0 && v > hz)
            {
                tip.ForeColor = Theme.Warn;
                tip.Text = $"比当前显示器（{hz}Hz）高：屏幕显示不出这么多帧，自己看会有点重复、发颤。导出没问题。";
                return;
            }
            tip.ForeColor = Theme.SubText;
            tip.Text = hz > 0 ? $"和显示器（{hz}Hz）对得上 ✓" : "刷新率读不到，按你的判断填";
        };
        box.TextChanged += (s, e) => validate();
        validate();

        cancelBtn.Click += (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
        okBtn.Click += (s, e) =>
        {
            if (!int.TryParse(box.Text.Trim(), out int v) || v < 1)
            {
                tip.ForeColor = Theme.Danger;
                tip.Text = "请填 1 以上的数字";
                return;
            }
            if (v > cap)
            {
                tip.ForeColor = Theme.Danger;
                tip.Text = cap > 360 ? $"当前最多 {cap} fps" : "超过 360 需要更高刷新率的显示器 + 能硬编的独显";
                return;
            }
            // 超过显示器刷新率不拦，只明确提醒一次；勾选「不再提醒」后只留黄字、不再弹确认
            if (!ConfirmFpsOver(hz, v)) return;
            _customFps = v;
            _suppressFpsDialog = true;
            try
            {
                _fpsPicker.SetItems(FpsItems());
                _fpsPicker.SelectedIndex = FpsCustomIndex;
            }
            finally { _suppressFpsDialog = false; }
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };

        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            // 取消就退回 144 fps，别停在一个没数值的「自定义」上
            _suppressFpsDialog = true;
            try { _fpsPicker.SelectedIndex = 3; } finally { _suppressFpsDialog = false; }
        }
        UpdateFpsInfo();
        UpdateSummary();
    }

    /// <summary>
    /// 选的帧率超过显示器刷新率时弹确认。已勾选「不再提醒」或读不到刷新率时直接放行。
    /// 返回 true = 照选的帧率继续；false = 退回改一下。
    /// </summary>
    private bool ConfirmFpsOver(int hz, int v)
    {
        if (hz <= 0 || v <= hz || _fpsWarnIgnored) return true;

        using var dlg = new Form
        {
            Text = "超过显示器刷新率",
            ClientSize = new Size(430, 214),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            Font = Theme.F(9f),
            AutoScaleMode = AutoScaleMode.Dpi
        };

        Lbl(dlg,
            $"显示器只有 {hz}Hz，{v} fps 在它上面显示不出来。\r\n\r\n自己看会觉得有点重复、发颤；导出本身没问题，放到高刷新率的设备上才看得出差别。",
            24, 20, 382, 72, 9f, false, Theme.Text);

        var chk = new CheckBox
        {
            Text = "我知道了，不再提醒",
            Location = new Point(24, 108),
            AutoSize = true,
            ForeColor = Theme.Text,
            Font = Theme.F(9f),
            Checked = false
        };
        dlg.Controls.Add(chk);

        bool proceed = false;
        var yes = new ModernButton { Text = $"还是按 {v} fps 导出", Location = new Point(196, 150), Size = new Size(106, 32), Kind = ModernButton.ButtonKind.Primary };
        var no = new ModernButton { Text = "改一下", Location = new Point(308, 150), Size = new Size(98, 32), Kind = ModernButton.ButtonKind.Secondary };
        yes.Click += (s, e) =>
        {
            if (chk.Checked) { _fpsWarnIgnored = true; SaveSettings(); }
            proceed = true;
            dlg.DialogResult = DialogResult.OK;
            dlg.Close();
        };
        no.Click += (s, e) => { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };
        dlg.Controls.Add(yes);
        dlg.Controls.Add(no);
        dlg.CancelButton = no;
        dlg.ActiveControl = no;

        dlg.ShowDialog(this);
        return proceed;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

    private bool IsCustomRange => _rangePicker.SelectedIndex == RangeCustomIndex;

    private double RangeSeconds
    {
        get
        {
            if (IsCustomRange) return Math.Max(0, _customEnd - _customStart);
            return RangeValues[Math.Clamp(_rangePicker.SelectedIndex, 0, RangeValues.Length - 1)];
        }
    }

    private void OpenCustomRangeDialog()
    {
        if (_info == null)
        {
            MessageBox.Show(this, "请先选择一个视频，再设置自定义片段。", "还没有视频", MessageBoxButtons.OK, MessageBoxIcon.Information);
            _rangePicker.SelectedIndex = _lastPresetIndex;
            return;
        }
        int dur = (int)Math.Max(1, Math.Round(_info.Duration));
        if (_customEnd <= _customStart || _customEnd > dur) { _customStart = 0; _customEnd = dur; }
        if (_customStart < 0) _customStart = 0;
        if (_customStart >= dur) _customStart = dur - 1;

        using var dlg = new Form
        {
            Text = "自定义片段",
            ClientSize = new Size(500, 430),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card, ForeColor = Theme.Text,
            Font = Theme.F(9f), AutoScaleMode = AutoScaleMode.Dpi
        };

        var preview = new PictureBox
        {
            Location = new Point(24, 14), Size = new Size(452, 176),
            BackColor = Color.Black, SizeMode = PictureBoxSizeMode.Zoom
        };
        dlg.Controls.Add(preview);
        Lbl(dlg, "预览：起点画面", 28, 18, 200, 18, 8.5f, false, Theme.SubText);

        var startVal = Lbl(dlg, "", 380, 198, 96, 20, 10f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var startSlider = new AccentSlider { Location = new Point(24, 220), Size = new Size(452, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = dur, Value = (int)Math.Round(_customStart) };

        Lbl(dlg, "结束时间", 24, 260, 200, 20, 10f, true, Theme.Text);
        var endVal = Lbl(dlg, "", 380, 260, 96, 20, 10f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var endSlider = new AccentSlider { Location = new Point(24, 282), Size = new Size(452, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = dur, Value = (int)Math.Round(_customEnd) };

        var infoLbl = Lbl(dlg, "", 24, 320, 452, 20, 9f, false, Theme.SubText);

        int frameToken = 0;
        async void ShowFrame(double t)
        {
            int myToken = ++frameToken;
            string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
            Directory.CreateDirectory(dir);
            string outPath = Path.Combine(dir, "clip_" + Guid.NewGuid().ToString("N") + ".jpg");
            bool ok = await Task.Run(() => FfmpegService.ExtractThumbnailAsync(_ffmpegPath, _info.Path, outPath, t));
            if (!ok || myToken != frameToken) { try { if (File.Exists(outPath)) File.Delete(outPath); } catch { } return; }
            Image bmp;
            try
            {
                using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var tmp = Image.FromStream(fs);
                bmp = new Bitmap(tmp);
                try { File.Delete(outPath); } catch { }
            }
            catch { return; }
            if (myToken != frameToken) { bmp.Dispose(); return; }
            var old = preview.Image;
            preview.Image = bmp;
            preview.Invalidate();
            if (old != null) old.Dispose();
        }

        void RefreshLabels()
        {
            startVal.Text = Theme.FormatTime(startSlider.Value);
            endVal.Text = Theme.FormatTime(endSlider.Value);
            infoLbl.Text = $"片段长度：{Theme.FormatTime(Math.Max(0, endSlider.Value - startSlider.Value))}（全片 {Theme.FormatTime(dur)}）";
        }
        startSlider.ValueChanged += (s, e) =>
        {
            if (startSlider.Value >= endSlider.Value) endSlider.Value = Math.Min(dur, startSlider.Value + 1);
            RefreshLabels();
            ShowFrame(startSlider.Value);
        };
        endSlider.ValueChanged += (s, e) =>
        {
            if (endSlider.Value <= startSlider.Value) startSlider.Value = Math.Max(0, endSlider.Value - 1);
            RefreshLabels();
            ShowFrame(startSlider.Value);
        };
        RefreshLabels();
        ShowFrame(startSlider.Value);

        // ---- 片段播放预览：抽帧序列后用 Timer 轮播 ----
        var playTimer = new System.Windows.Forms.Timer { Interval = 100 };
        var playFrames = new List<string>();
        int playIndex = 0;
        string playDir = Path.Combine(Path.GetTempPath(), "VideoStudio", "preview_" + Guid.NewGuid().ToString("N"));

        void ShowImage(PictureBox pb, string path)
        {
            Image bmp;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var tmp = Image.FromStream(fs))
                bmp = new Bitmap(tmp);
            var old = pb.Image;
            pb.Image = bmp;
            pb.Invalidate();
            if (old != null) old.Dispose();
        }
        void StopPlay() => playTimer.Stop();
        void CleanupPlay()
        {
            StopPlay();
            foreach (var f in playFrames) { try { File.Delete(f); } catch { } }
            playFrames.Clear();
            try { Directory.Delete(playDir, true); } catch { }
        }
        playTimer.Tick += (ts, te) =>
        {
            if (playIndex >= playFrames.Count) { StopPlay(); return; }
            ShowImage(preview, playFrames[playIndex]);
            playIndex++;
        };

        var previewBtn = new ModernButton
        {
            Text = "预览片段",
            Kind = ModernButton.ButtonKind.Secondary,
            Location = new Point(24, 372), Size = new Size(120, 38)
        };
        previewBtn.Click += async (s, e) =>
        {
            int startSec = startSlider.Value, endSec = endSlider.Value;
            if (endSec <= startSec) { infoLbl.Text = "片段长度为 0，无法预览"; return; }
            previewBtn.Enabled = false;
            StopPlay();
            CleanupPlay();
            double len = endSec - startSec;
            infoLbl.Text = "正在抽取预览帧…";
            var frames = await Task.Run(() => FfmpegService.ExtractFrameSequenceAsync(_ffmpegPath, _info.Path, startSec, len, 10, 452, playDir));
            if (frames.Count == 0) { infoLbl.Text = "预览抽取失败"; previewBtn.Enabled = true; return; }
            playFrames = frames;
            playIndex = 0;
            playTimer.Start();
            infoLbl.Text = $"预览中：{Theme.FormatTime(startSec)}–{Theme.FormatTime(endSec)}（{playFrames.Count} 帧）";
            previewBtn.Enabled = true;
        };
        dlg.FormClosing += (s, e) => CleanupPlay();

        var ok = new ModernButton { Text = "确定", Kind = ModernButton.ButtonKind.Primary, Location = new Point(316, 372), Size = new Size(88, 38), DialogResult = DialogResult.OK };
        var cancel = new ModernButton { Text = "取消", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(412, 372), Size = new Size(88, 38), DialogResult = DialogResult.Cancel };
        dlg.Controls.Add(startSlider);
        dlg.Controls.Add(endSlider);
        dlg.Controls.Add(previewBtn);
        dlg.Controls.Add(ok);
        dlg.Controls.Add(cancel);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK)
        {
            frameToken++;
            _rangePicker.SelectedIndex = _lastPresetIndex;
            return;
        }
        frameToken++;
        _customStart = startSlider.Value;
        _customEnd = endSlider.Value;
    }

    private void OpenEditDialog()
    {
        using var dlg = new Form
        {
            Text = "画面剪辑 / 字幕 / 水印",
            ClientSize = new Size(520, 630),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card, ForeColor = Theme.Text,
            Font = Theme.F(9f), AutoScaleMode = AutoScaleMode.Dpi
        };

        Lbl(dlg, "旋转", 24, 18, 80, 26, 10f, true, Theme.Text);
        var rot = new Picker { Location = new Point(110, 16), Size = new Size(386, 30) };
        rot.SetItems(new[] { "不旋转", "顺时针 90°", "180°", "270°" });
        rot.SelectedIndex = _rotIdx;
        dlg.Controls.Add(rot);

        var flipH = new ToggleSwitch { Location = new Point(110, 60), Checked = _flipH };
        dlg.Controls.Add(flipH);
        Lbl(dlg, "水平翻转（镜像）", 170, 60, 300, 24, 9.5f, false, Theme.Text);

        var flipV = new ToggleSwitch { Location = new Point(110, 100), Checked = _flipV };
        dlg.Controls.Add(flipV);
        Lbl(dlg, "垂直翻转（上下颠倒）", 170, 100, 300, 24, 9.5f, false, Theme.Text);

        Lbl(dlg, "裁剪缩放", 24, 140, 80, 26, 10f, true, Theme.Text);
        var cropVal = Lbl(dlg, $"{_cropPct}%", 420, 140, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var crop = new AccentSlider { Location = new Point(110, 140), Size = new Size(300, 28), AccentColor = Theme.Accent, Minimum = 60, Maximum = 100, Value = _cropPct };
        dlg.Controls.Add(crop);
        crop.ValueChanged += (s, e) => cropVal.Text = $"{crop.Value}%";

        Lbl(dlg, "变速", 24, 182, 80, 26, 10f, true, Theme.Text);
        var spdVal = Lbl(dlg, $"{_speedPct}%", 420, 182, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var spd = new AccentSlider { Location = new Point(110, 182), Size = new Size(300, 28), AccentColor = Theme.Violet, Minimum = 50, Maximum = 200, Value = _speedPct };
        dlg.Controls.Add(spd);
        spd.ValueChanged += (s, e) => spdVal.Text = $"{spd.Value}%";

        var rev = new ToggleSwitch { Location = new Point(110, 224), Checked = _reverse };
        dlg.Controls.Add(rev);
        Lbl(dlg, "倒放（整段反向，核显上较占内存）", 170, 224, 300, 24, 9.5f, false, Theme.Text);

        // ---- 字幕文字 ----
        Lbl(dlg, "字幕文字", 24, 262, 472, 24, 10f, true, Theme.SubText);
        var txt = new TextBox
        {
            Location = new Point(110, 290), Size = new Size(386, 30), Text = _subtitleText,
            BackColor = Theme.Input, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(9.5f)
        };
        dlg.Controls.Add(txt);

        Lbl(dlg, "字号", 24, 332, 80, 26, 10f, true, Theme.Text);
        var szVal = Lbl(dlg, $"{_subtitleSize}", 420, 332, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var sz = new AccentSlider { Location = new Point(110, 332), Size = new Size(300, 28), AccentColor = Theme.Accent, Minimum = 10, Maximum = 120, Value = _subtitleSize };
        dlg.Controls.Add(sz);
        sz.ValueChanged += (s, e) => szVal.Text = $"{sz.Value}";

        Lbl(dlg, "颜色", 24, 374, 80, 26, 10f, true, Theme.Text);
        var col = new Picker { Location = new Point(110, 372), Size = new Size(176, 30) };
        col.SetItems(SubColorLabels); col.SelectedIndex = _subtitleColor;
        dlg.Controls.Add(col);
        Lbl(dlg, "位置", 300, 374, 60, 26, 10f, true, Theme.Text);
        var pos = new Picker { Location = new Point(366, 372), Size = new Size(130, 30) };
        pos.SetItems(PosLabels); pos.SelectedIndex = _subtitlePos;
        dlg.Controls.Add(pos);

        // ---- 图片水印 ----
        Lbl(dlg, "图片水印", 24, 416, 472, 24, 10f, true, Theme.SubText);
        var wmPath = _watermarkPath;
        var wmBtn = new ModernButton { Text = "选择图片", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(110, 444), Size = new Size(120, 32) };
        dlg.Controls.Add(wmBtn);
        var wmName = Lbl(dlg, string.IsNullOrEmpty(wmPath) ? "未选择（关闭水印）" : Path.GetFileName(wmPath), 246, 444, 250, 32, 9f, false, Theme.SubText, ContentAlignment.MiddleLeft);
        wmBtn.Click += (s, e) =>
        {
            using var of = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.webp;*.bmp|所有文件|*.*" };
            if (of.ShowDialog(this) == DialogResult.OK) { wmPath = of.FileName; wmName.Text = Path.GetFileName(wmPath); }
        };

        Lbl(dlg, "位置", 24, 486, 46, 26, 10f, true, Theme.Text);
        var wmPos = new Picker { Location = new Point(72, 484), Size = new Size(150, 30) };
        wmPos.SetItems(PosLabels); wmPos.SelectedIndex = _watermarkPos;
        dlg.Controls.Add(wmPos);
        Lbl(dlg, "大小", 236, 486, 40, 26, 10f, true, Theme.Text);
        var wmScaleVal = Lbl(dlg, $"{_watermarkScalePct}%", 420, 486, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var wmScale = new AccentSlider { Location = new Point(280, 484), Size = new Size(134, 28), AccentColor = Theme.Violet, Minimum = 5, Maximum = 60, Value = _watermarkScalePct };
        dlg.Controls.Add(wmScale);
        wmScale.ValueChanged += (s, e) => wmScaleVal.Text = $"{wmScale.Value}%";

        Lbl(dlg, "透明度", 24, 528, 80, 26, 10f, true, Theme.Text);
        var opVal = Lbl(dlg, $"{_watermarkOpacity}%", 420, 528, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var op = new AccentSlider { Location = new Point(110, 528), Size = new Size(300, 28), AccentColor = Theme.Accent, Minimum = 20, Maximum = 100, Value = _watermarkOpacity };
        dlg.Controls.Add(op);
        op.ValueChanged += (s, e) => opVal.Text = $"{op.Value}%";

        var reset = new ModernButton { Text = "重置默认", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(24, 578), Size = new Size(120, 38) };
        reset.Click += (s, e) =>
        {
            rot.SelectedIndex = 0;
            flipH.Checked = false; flipV.Checked = false;
            crop.Value = 100; cropVal.Text = "100%";
            spd.Value = 100; spdVal.Text = "100%";
            rev.Checked = false;
            txt.Text = "";
            sz.Value = 24; szVal.Text = "24";
            col.SelectedIndex = 0;
            pos.SelectedIndex = 3;
            wmPath = ""; wmName.Text = "未选择（关闭水印）";
            wmPos.SelectedIndex = 1;
            wmScale.Value = 20; wmScaleVal.Text = "20%";
            op.Value = 85; opVal.Text = "85%";
        };
        dlg.Controls.Add(reset);

        var ok = new ModernButton { Text = "确定", Kind = ModernButton.ButtonKind.Primary, Location = new Point(316, 578), Size = new Size(88, 38), DialogResult = DialogResult.OK };
        var cancel = new ModernButton { Text = "取消", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(412, 578), Size = new Size(88, 38), DialogResult = DialogResult.Cancel };
        dlg.Controls.Add(ok);
        dlg.Controls.Add(cancel);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _rotIdx = rot.SelectedIndex;
        _flipH = flipH.Checked;
        _flipV = flipV.Checked;
        _cropPct = crop.Value;
        _speedPct = spd.Value;
        _reverse = rev.Checked;
        _subtitleText = txt.Text.Trim();
        _subtitleSize = sz.Value;
        _subtitleColor = col.SelectedIndex;
        _subtitlePos = pos.SelectedIndex;
        _watermarkPath = wmPath ?? "";
        _watermarkScalePct = wmScale.Value;
        _watermarkPos = wmPos.SelectedIndex;
        _watermarkOpacity = op.Value;
        UpdateSummary();
    }

    private void OpenCutDialog()
    {
        if (_info == null)
        {
            MessageBox.Show(this, "请先选择一个视频，再打开剪辑片段。", "还没有视频", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var dlg = new CutEditDialog(_info.Path, _info.Duration, _clips, _ffmpegPath, _info.Fps);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _clips = dlg.ResultClips ?? new List<ClipSegment>();
        if (_clips.Count > 0)
            SetStatus($"已设置剪辑：保留 {_clips.Count} 段，共 {Theme.FormatTime(_clips.Sum(c => Math.Max(0, c.End - c.Start)))}", Theme.Good);
        else
            SetStatus("剪辑已清空：使用完整原片", Theme.SubText);
        UpdateSummary();
    }

    private async Task OpenAudioConvertDialogAsync()
    {
        try
        {
            var st = await GetEngineAsync();
            string defIn = _info != null && File.Exists(_info.Path) ? _info.Path : "";
            string defDir = Directory.Exists(_outDirBox.Text.Trim()) ? _outDirBox.Text.Trim() : "";
            using var dlg = new AudioConvertForm(st.Ffmpeg, defIn, defDir);
            dlg.ShowDialog(this);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "打开音频格式转换失败：\n" + ex.Message, "音频格式转换", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenAudioDialog()
    {
        using var dlg = new Form
        {
            Text = "音频调节",
            ClientSize = new Size(500, 440),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card, ForeColor = Theme.Text,
            Font = Theme.F(9f), AutoScaleMode = AutoScaleMode.Dpi
        };

        Lbl(dlg, "音效预设", 24, 18, 80, 26, 10f, true, Theme.Text);
        var preset = new Picker { Location = new Point(110, 16), Size = new Size(366, 30) };
        preset.SetItems(new[] { "原声（不加工）", "3D 环绕（戴耳机）", "超重低音", "浴室", "音乐厅", "听筒", "钢琴", "流行时尚", "蓝调", "清澈人声" });
        preset.SelectedIndex = _audioPreset;
        dlg.Controls.Add(preset);

        Lbl(dlg, "音量增强", 24, 64, 80, 26, 10f, true, Theme.Text);
        var volVal = Lbl(dlg, "", 400, 64, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var vol = new AccentSlider { Location = new Point(110, 64), Size = new Size(280, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 100, Value = _audioVolume };
        dlg.Controls.Add(vol);

        Lbl(dlg, "降噪", 24, 110, 80, 26, 10f, true, Theme.Text);
        var denVal = Lbl(dlg, "", 400, 110, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var den = new AccentSlider { Location = new Point(110, 110), Size = new Size(280, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 100, Value = _audioDen };
        dlg.Controls.Add(den);

        Lbl(dlg, "低音", 24, 156, 80, 26, 10f, true, Theme.Text);
        var bassVal = Lbl(dlg, "", 400, 156, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var bass = new AccentSlider { Location = new Point(110, 156), Size = new Size(280, 28), AccentColor = Theme.Violet, Minimum = 0, Maximum = 100, Value = _audioBass };
        dlg.Controls.Add(bass);

        Lbl(dlg, "高音", 24, 202, 80, 26, 10f, true, Theme.Text);
        var trebVal = Lbl(dlg, "", 400, 202, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var treb = new AccentSlider { Location = new Point(110, 202), Size = new Size(280, 28), AccentColor = Theme.Violet, Minimum = 0, Maximum = 100, Value = _audioTreble };
        dlg.Controls.Add(treb);

        Lbl(dlg, "压缩", 24, 248, 80, 26, 10f, true, Theme.Text);
        var compVal = Lbl(dlg, "", 400, 248, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var comp = new AccentSlider { Location = new Point(110, 248), Size = new Size(280, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 100, Value = _audioComp };
        dlg.Controls.Add(comp);

        Lbl(dlg, "响度", 24, 294, 80, 26, 10f, true, Theme.Text);
        var loudVal = Lbl(dlg, "", 400, 294, 76, 26, 9.5f, true, Theme.Accent, ContentAlignment.MiddleRight);
        var loud = new AccentSlider { Location = new Point(110, 294), Size = new Size(280, 28), AccentColor = Theme.Accent, Minimum = 0, Maximum = 100, Value = _audioLoud };
        dlg.Controls.Add(loud);

        void Refresh()
        {
            double db = (vol.Value - 50) / 4.0;
            volVal.Text = $"{(db >= 0 ? "+" : "")}{db:0.#}dB";
            denVal.Text = $"{den.Value}%";
            bassVal.Text = bass.Value == 50 ? "中性" : $"{bass.Value}%";
            trebVal.Text = treb.Value == 50 ? "中性" : $"{treb.Value}%";
            compVal.Text = $"{comp.Value}%";
            loudVal.Text = $"{loud.Value}%";
        }
        vol.ValueChanged += (s, e) => Refresh();
        den.ValueChanged += (s, e) => Refresh();
        bass.ValueChanged += (s, e) => Refresh();
        treb.ValueChanged += (s, e) => Refresh();
        comp.ValueChanged += (s, e) => Refresh();
        loud.ValueChanged += (s, e) => Refresh();
        Refresh();

        var reset = new ModernButton { Text = "重置默认", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(24, 362), Size = new Size(120, 38) };
        reset.Click += (s, e) =>
        {
            preset.SelectedIndex = 0;
            vol.Value = 50; den.Value = 0; bass.Value = 50; treb.Value = 50; comp.Value = 0; loud.Value = 50;
            Refresh();
        };
        dlg.Controls.Add(reset);

        var ok = new ModernButton { Text = "确定", Kind = ModernButton.ButtonKind.Primary, Location = new Point(316, 362), Size = new Size(88, 38), DialogResult = DialogResult.OK };
        var cancel = new ModernButton { Text = "取消", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(412, 362), Size = new Size(88, 38), DialogResult = DialogResult.Cancel };
        dlg.Controls.Add(ok);
        dlg.Controls.Add(cancel);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        _audioPreset = preset.SelectedIndex;
        _audioVolume = vol.Value;
        _audioDen = den.Value;
        _audioBass = bass.Value;
        _audioTreble = treb.Value;
        _audioComp = comp.Value;
        _audioLoud = loud.Value;
        UpdateSummary();
    }

    private void UpdateBlurUi()    {
        bool dir = _blurMode.SelectedIndex == 1;
        _blurAngleLabel.Visible = dir;
        _angleSlider.Visible = dir;
        _angleVal.Visible = dir;
        _blurHint.Text = dir
            ? "沿指定方向拉伸像素，适合速度感镜头、转场与文字特效；强度越大拖影越长，4K 输出时按分辨率自动缩放。"
            : "把相邻多帧叠加，模拟相机快门拖影，让运动更顺滑、更有电影感。帧率越高拖影越细腻；速度快，适合实拍、游戏、动漫。";
        UpdateBlurLabels();
    }

    private void UpdateBlurLabels()
    {
        bool dir = _blurMode.SelectedIndex == 1;
        if (dir)
        {
            int outW = _info != null ? _info.Width : 1920;
            double s = _blurSlider.Value / 100.0;
            double radius = Math.Max(1.0, s * 60.0 * outW / 1920.0);
            _blurVal.Text = $"{radius:0.#} px";
            int a = _angleSlider.Value;
            _angleVal.Text = a == 0 ? "0° 水平" : (a == 90 ? "90° 垂直" : $"{a}°");
        }
        else
        {
            _blurVal.Text = _blurSlider.Value + "%";
        }
    }

    private void UpdateSharpLabel()
    {
        _sharpVal.Text = _sharpSlider.Value.ToString();
    }

    private void UpdateCanvasLabel()
    {
        if (_info == null)
        {
            _canvasLabel.Text = "输出画布：选择视频后显示";
            return;
        }
        if (!_tglUpscale.Checked)
        {
            _canvasLabel.Text = $"输出画布：{_info.Width} × {_info.Height}（保持原分辨率）";
            return;
        }
        GetTargetSize(out int tw, out int th);
        bool portrait = _info.Height > _info.Width;
        int cw = portrait ? th : tw;
        int ch = portrait ? tw : th;
        if (_info.Width == cw && _info.Height == ch)
            _canvasLabel.Text = $"输出画布：{cw} × {ch}（源已达标，仅锐化）";
        else
            _canvasLabel.Text = $"输出画布：{cw} × {ch}（保持原比例）";
    }

    /// <summary>
    /// 选的帧率超过这台显示器刷新率时的提醒语（只提醒，不改用户的选择 —— 导出照样按选的帧率来）。
    /// 刷新率读不到（远程桌面 / 虚拟机）就不提醒。
    /// </summary>
    private string MonitorOverNote(int fps)
    {
        int hz = DisplayRefreshHz();
        if (hz <= 0 || fps <= hz) return "";
        return $"⚠ 你选的 {fps} fps 比显示器（{hz}Hz）高：屏幕本身显示不出这么多帧，自己看会觉得有点重复、发颤。导出照样按 {fps} fps 存，放到高刷新率的设备上才看得出差别。";
    }

    private void UpdateFpsInfo()
    {
        int target = TargetFps;
        string over = _tglFps.Checked ? MonitorOverNote(target) : "";

        // 说明区平时是插帧方式的说明；超过显示器刷新率时在最上面顶一条黄色提醒
        if (_fpsHint != null)
        {
            _fpsHint.Text = over.Length > 0 ? over + "\r\n" + FpsHintBase : FpsHintBase;
            _fpsHint.ForeColor = over.Length > 0 ? Theme.Warn : Theme.SubText;
        }

        if (_info == null)
        {
            int hzNow = DisplayRefreshHz();
            string hzText = hzNow > 0 ? $"显示器 {hzNow}Hz" : "刷新率读不到";
            _fpsInfoLabel.Text = over.Length > 0
                ? $"输出 {target} fps（比显示器快，自己看没效果）"
                : $"{hzText} · 选择视频后显示帧率变化";
            return;
        }
        if (!_tglFps.Checked)
        {
            _fpsInfoLabel.Text = $"保持源帧率 {_info.FpsText}";
            return;
        }
        double src = _info.Fps;
        if (target > src + 0.05)
        {
            string qname = _fpsQualityPicker.SelectedIndex == 2 ? "帧混合 · 快" : (_fpsQualityPicker.SelectedIndex == 1 ? "高精度运动补偿 · 很慢" : "运动补偿 · 较慢");
            _fpsInfoLabel.Text = $"源 {_info.FpsText} → 输出 {target} fps（{qname}）";
        }
        else if (target < src - 0.05)
        {
            _fpsInfoLabel.Text = $"源 {_info.FpsText} → 输出 {target} fps（抽帧）";
        }
        else
        {
            _fpsInfoLabel.Text = $"源已是 {_info.FpsText}，无需插帧";
        }
    }

    private void UpdateHdrUi()
{
        bool hdr10 = _hdrPicker.SelectedIndex == 3;
        // 编码格式与加速在 HDR10 档也保持可点；HDR10 实际强制 HEVC 10bit（H.264 无法承载 PQ + 10bit），选了也会自动按 HEVC 走
        _codecPicker.Enabled = !_processing;
        _accelPicker.Enabled = !_processing;
        _tipLabel.Text = hdr10
            ? "真 HDR10：HEVC 10-bit + BT.2020/PQ 元数据。加速只作用于解码（自动 / Intel 核显硬解）；编码固定 HEVC 10bit（选 H.264 也会自动按 HEVC 输出），部分老款核显没有 10-bit 硬编，这种情况编码走 CPU x265，建议先用「仅前 3 秒」测试。"
            : DefaultTip;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        if (_info == null)
        {
            _summaryLabel.Text = "输出：等待选择视频";
            return;
        }
        int w = _info.Width, h = _info.Height;
        if (_tglUpscale.Checked)
        {
            GetTargetSize(out int tw, out int th);
            bool portrait = _info.Height > _info.Width;
            w = portrait ? th : tw;
            h = portrait ? tw : th;
        }
        int fps = _tglFps.Checked ? TargetFps : (int)Math.Round(_info.Fps);
        string range = IsCustomRange
            ? $"片段 {Theme.FormatTime(_customStart)}–{Theme.FormatTime(_customEnd)}"
            : (RangeSeconds > 0.01 ? $"仅前{(int)RangeSeconds}秒" : "完整视频");
        var feats = new List<string>();
        if (_tglBlur.Checked) feats.Add("动态模糊");
        if (_tglUpscale.Checked) feats.Add("超清重制");
        if (_tglFps.Checked) feats.Add($"{fps}帧插帧");
        if (_hdrPicker.SelectedIndex == 1) feats.Add("HDR 增强");
        else if (_hdrPicker.SelectedIndex == 2) feats.Add("HDR 强效");
        else if (_hdrPicker.SelectedIndex == 3) feats.Add("HDR10");
        if (_audioPicker.SelectedIndex == 1) feats.Add("音频超分");
        else if (_audioPicker.SelectedIndex == 2) feats.Add("无损音频");
        else if (_audioPicker.SelectedIndex == 3) feats.Add("无损母带");
        else if (_audioPicker.SelectedIndex == 4) feats.Add("母带精修");
        else if (_audioPicker.SelectedIndex == 5) feats.Add("手动调音");
        else if (_audioPicker.SelectedIndex == 6) feats.Add("杜比 5.1");
        if (_audioPreset > 0) feats.Add(new[] { "3D环绕", "超重低音", "浴室", "音乐厅", "听筒", "钢琴", "流行", "蓝调", "清澈人声" }[_audioPreset - 1]);
        if (_grayPicker.SelectedIndex > 0)
            feats.Add(new[] { "黑白·普通", "黑白·淡一点", "黑白·黑得狠", "黑白·最浓", "黑白·老电影", "老照片·发黄" }[Math.Clamp(_grayPicker.SelectedIndex - 1, 0, 5)]);
        if (_rotIdx != 0) feats.Add("旋转");
        if (_flipH || _flipV) feats.Add("镜像");
        if (_cropPct < 100) feats.Add("裁剪");
        if (_speedPct != 100) feats.Add($"{_speedPct}% 变速");
        if (_reverse) feats.Add("倒放");
        if (_clips != null && _clips.Count > 0)
            feats.Add($"剪辑 {_clips.Count} 段（{Theme.FormatTime(_clips.Sum(c => Math.Max(0, c.End - c.Start)))}）");
        if (!string.IsNullOrWhiteSpace(_subtitleText)) feats.Add("字幕");
        if (!string.IsNullOrWhiteSpace(_watermarkPath)) feats.Add("水印");
        string featText = feats.Count > 0 ? string.Join(" + ", feats) : "未启用功能";
        _summaryLabel.Text = $"输出 {w}×{h} · {fps} fps · {range}\n{featText}";

        if (!_processing)
        {
            _startBtn.Enabled = _ready && _info != null;
        }
    }

    private void SetStatus(string text, Color color)
    {
        _statusLabel.Text = text;
        _statusLabel.ForeColor = color;
    }

    // ------------------------------------------------------------------ input

    private async Task OpenOnlineDialogAsync()
    {
        if (_processing) return;
        using var dlg = new Form
        {
            Text = "在线下载",
            ClientSize = new Size(500, 250),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false, MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Theme.Card, ForeColor = Theme.Text,
            Font = Theme.F(9f), AutoScaleMode = AutoScaleMode.Dpi
        };

        Lbl(dlg, "粘贴视频链接（B站 / 抖音 / 小红书，仅下载你有权使用的视频）", 24, 18, 452, 20, 10f, true, Theme.Text);
        var urlBox = new TextBox
        {
            Location = new Point(24, 46), Size = new Size(452, 28),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 18, 27), ForeColor = Theme.Text,
            Font = Theme.F(9.2f)
        };
        dlg.Controls.Add(urlBox);

        Lbl(dlg, "清晰度", 24, 88, 60, 26, 8.6f, false, Theme.SubText);
        var quality = new Picker { Location = new Point(86, 85), Size = new Size(220, 30) };
        quality.SetItems(new[] { "最佳画质", "1080P", "720P", "480P" });
        quality.SelectedIndex = 0;
        dlg.Controls.Add(quality);

        var status = Lbl(dlg, "输入链接后点击「解析并下载」", 24, 140, 452, 20, 9f, false, Theme.SubText);
        var progress = new GradientProgress { Location = new Point(24, 168), Size = new Size(452, 10) };
        dlg.Controls.Add(progress);

        var ok = new ModernButton { Text = "解析并下载", Kind = ModernButton.ButtonKind.Primary, Location = new Point(316, 196), Size = new Size(116, 38), Enabled = false };
        var cancel = new ModernButton { Text = "取消", Kind = ModernButton.ButtonKind.Secondary, Location = new Point(438, 196), Size = new Size(56, 38) };
        dlg.Controls.Add(ok);
        dlg.Controls.Add(cancel);
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        using var cts = new CancellationTokenSource();
        bool downloading = false;
        cancel.Click += (s, e) =>
        {
            if (downloading)
            {
                // 下载中点取消：只取消下载，不关窗口，等后台任务收尾后再让用户决定
                try { cts.Cancel(); } catch { }
                status.ForeColor = Theme.SubText;
                status.Text = "正在取消下载…";
                cancel.Enabled = false;
                ok.Enabled = false;
                return;
            }
            dlg.Close();
        };
        urlBox.TextChanged += (s, e) => { if (!downloading && !cts.IsCancellationRequested) ok.Enabled = !string.IsNullOrWhiteSpace(urlBox.Text); };

        string downloaded = null;
        ok.Click += async (s, e) =>
        {
            string url = urlBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(url)) return;
            downloading = true;
            ok.Enabled = false;
            cancel.Text = "取消下载";
            cancel.Enabled = true;
            urlBox.Enabled = false;
            quality.Enabled = false;
            progress.Value = 0;
            status.ForeColor = Theme.SubText;
            try
            {
                status.Text = "正在解析视频…";
                var engine = await GetEngineAsync();
                string outDir = string.IsNullOrWhiteSpace(_outDirBox.Text) ? Environment.GetFolderPath(Environment.SpecialFolder.Desktop) : _outDirBox.Text;
                var probe = await OnlineDownloader.ProbeAsync(url, cts.Token);
                status.Text = $"已找到：{probe.Title}（{Theme.FormatTime(probe.Duration)}），开始下载…";
                downloaded = await OnlineDownloader.DownloadAsync(url, quality.SelectedIndex, outDir, engine.Ffmpeg,
                    pc => progress.Value = (float)(pc / 100.0), cts.Token);
                downloading = false;
                status.Text = "下载完成，正在导入工坊…";
                dlg.DialogResult = DialogResult.OK;
                dlg.Close();
            }
            catch (OperationCanceledException)
            {
                downloading = false;
                if (!dlg.IsDisposed)
                {
                    status.ForeColor = Theme.SubText;
                    status.Text = "已取消下载。关闭窗口后可重新打开再下载。";
                    urlBox.Enabled = false;
                    quality.Enabled = false;
                    cancel.Text = "关闭";
                    cancel.Enabled = true;
                    ok.Enabled = false;
                }
            }
            catch (Exception ex)
            {
                downloading = false;
                if (!dlg.IsDisposed)
                {
                    status.ForeColor = Theme.Warn;
                    status.Text = "失败：" + ex.Message;
                    urlBox.Enabled = true;
                    quality.Enabled = true;
                    cancel.Text = "取消";
                    cancel.Enabled = true;
                    ok.Enabled = true;
                }
            }
        };
        dlg.FormClosing += (s, e) =>
        {
            if (downloading)
            {
                try { cts.Cancel(); } catch { }
            }
        };

        if (dlg.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(downloaded)) return;
        await LoadVideoAsync(downloaded);
    }

    private async void PickVideo()
    {
        if (_processing) return;
        using var dlg = new OpenFileDialog
        {
            Title = "选择视频文件",
            Filter = "视频文件|*.mp4;*.mov;*.mkv;*.avi;*.flv;*.webm;*.m4v;*.m4s;*.ts;*.wmv;*.mpg;*.mpeg;*.3gp;*.m2ts|所有文件|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            await LoadVideoAsync(dlg.FileName);
        }
    }

    private void PickFolder()
    {
        if (_processing) return;
        using var dlg = new FolderBrowserDialog
        {
            Description = "选择处理后的视频保存到哪个文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true
        };
        string current = _outDirBox.Text.Trim();
        if (Directory.Exists(current)) dlg.SelectedPath = current;
        else if (_info != null && Directory.Exists(Path.GetDirectoryName(_info.Path))) dlg.SelectedPath = Path.GetDirectoryName(_info.Path);
        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            _outDirBox.Text = dlg.SelectedPath;
        }
    }

    private void ClearTempFiles()
    {
        int n = 0;
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
            if (Directory.Exists(dir))
            {
                foreach (var f in Directory.GetFiles(dir))
                {
                    try { File.Delete(f); n++; } catch { }
                }
            }
        }
        catch { }
        SetStatus("已清理 " + n + " 个临时文件", Theme.SubText);
    }

    private void OpenSettingsDialog()
    {
        using var dlg = new Form
        {
            Text = "设置",
            ClientSize = new Size(520, 780),
            BackColor = Theme.Bg,
            ForeColor = Theme.Text,
            FormBorderStyle = FormBorderStyle.FixedSingle,
            MaximizeBox = false,
            MinimizeBox = false,
            StartPosition = FormStartPosition.CenterParent,
            Font = Theme.F(9f)
        };

        var bottomPanel = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Theme.Bg };
        dlg.Controls.Add(bottomPanel);
        var content = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
        dlg.Controls.Add(content);

        Lbl(content, "设置", 24, 16, 200, 28, 15f, true, Theme.Text);

        // ---------- 外观卡片 ----------
        var cardLook = new RoundedPanel { Location = new Point(20, 56), Size = new Size(480, 120) };
        content.Controls.Add(cardLook);
        Lbl(cardLook, "外观 · 强调色", 16, 12, 300, 22, 9.6f, true, Theme.Text);

        var swatches = new Button[Theme.AccentChoices.Length];
        int curAccent = _accentIdx;
        void PaintSwatches()
        {
            for (int i = 0; i < swatches.Length; i++)
            {
                swatches[i].BackColor = Theme.AccentChoices[i];
                swatches[i].FlatAppearance.BorderColor = i == curAccent ? Color.White : Theme.CardBorder;
                swatches[i].FlatAppearance.BorderSize = i == curAccent ? 2 : 1;
            }
        }
        for (int i = 0; i < Theme.AccentChoices.Length; i++)
        {
            int idx = i;
            var b = new Button
            {
                Location = new Point(16 + i * 58, 44),
                Size = new Size(44, 44),
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Tag = idx
            };
            b.Click += (s, e) =>
            {
                curAccent = idx;
                _accentIdx = idx;
                ApplyAccent();
                PaintSwatches();
                this.Invalidate(true);
            };
            cardLook.Controls.Add(b);
            swatches[i] = b;
        }
        PaintSwatches();
        Lbl(cardLook, "外观模式：深色（浅色模式将在后续版本提供）", 16, 90, 400, 20, 8.4f, false, Theme.SubText);

        // ---------- 输出卡片 ----------
        var cardOut = new RoundedPanel { Location = new Point(20, 188), Size = new Size(480, 96) };
        content.Controls.Add(cardOut);
        Lbl(cardOut, "输出", 16, 12, 300, 22, 9.6f, true, Theme.Text);
        Lbl(cardOut, "成片保存文件夹", 16, 42, 100, 22, 8.6f, false, Theme.SubText);
        var dirBox = new TextBox
        {
            Location = new Point(130, 40),
            Size = new Size(256, 28),
            ReadOnly = true,
            BackColor = Color.FromArgb(13, 18, 27),
            ForeColor = Theme.Text,
            Text = _outDirBox.Text.Trim()
        };
        cardOut.Controls.Add(dirBox);
        var dirBtn = new ModernButton { Text = "浏览…", Location = new Point(396, 39), Size = new Size(68, 28) };
        dirBtn.Click += (s, e) =>
        {
            using var fbd = new FolderBrowserDialog
            {
                Description = "选择成片保存文件夹",
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true
            };
            if (Directory.Exists(_outDirBox.Text.Trim())) fbd.SelectedPath = _outDirBox.Text.Trim();
            if (fbd.ShowDialog(dlg) == DialogResult.OK)
            {
                _outDirBox.Text = fbd.SelectedPath;
                dirBox.Text = fbd.SelectedPath;
            }
        };
        cardOut.Controls.Add(dirBtn);

        // ---------- 处理偏好卡片 ----------
        var cardPref = new RoundedPanel { Location = new Point(20, 290), Size = new Size(480, 208) };
        content.Controls.Add(cardPref);
        Lbl(cardPref, "处理偏好", 16, 12, 300, 22, 9.6f, true, Theme.Text);

        var remember = new ToggleSwitch { Location = new Point(16, 46), Size = new Size(46, 24), Checked = _remember };
        cardPref.Controls.Add(remember);
        Lbl(cardPref, "记住上次使用的参数", 78, 46, 300, 24, 9f, false, Theme.Text);

        var cleanExit = new ToggleSwitch { Location = new Point(16, 84), Size = new Size(46, 24), Checked = _cleanTempOnExit };
        cardPref.Controls.Add(cleanExit);
        Lbl(cardPref, "退出时自动清理临时文件", 78, 84, 300, 24, 9f, false, Theme.Text);

        var openDone = new ToggleSwitch { Location = new Point(16, 122), Size = new Size(46, 24), Checked = _openFolderOnDone };
        cardPref.Controls.Add(openDone);
        Lbl(cardPref, "处理完成后自动打开输出文件夹", 78, 122, 300, 24, 9f, false, Theme.Text);

        Lbl(cardPref, "默认处理范围", 16, 160, 120, 22, 8.6f, false, Theme.SubText);
        var rangeDefault = new Picker { Location = new Point(126, 158), Size = new Size(260, 30) };
        rangeDefault.SetItems(new[] { "完整视频", "仅前 3 秒（快速测试）", "仅前 5 秒（试效果）", "仅前 10 秒（试效果）", "仅前 30 秒（试效果）" });
        rangeDefault.SelectedIndex = Math.Clamp(_rangePicker.SelectedIndex, 0, 4);
        cardPref.Controls.Add(rangeDefault);

        // ---------- 高级卡片 ----------
        var cardAdv = new RoundedPanel { Location = new Point(20, 510), Size = new Size(480, 184) };
        content.Controls.Add(cardAdv);
        Lbl(cardAdv, "高级", 16, 12, 300, 22, 9.6f, true, Theme.Text);

        Lbl(cardAdv, "编码线程", 16, 46, 120, 22, 8.6f, false, Theme.SubText);
        var threadPicker = new Picker { Location = new Point(126, 44), Size = new Size(260, 30) };
        threadPicker.SetItems(new[] { "自动（吃满全部核心）", "满核 4 线程" });
        threadPicker.SelectedIndex = Math.Clamp(_threadIdx, 0, ThreadChoices.Length - 1);
        cardAdv.Controls.Add(threadPicker);

        var soundDone = new ToggleSwitch { Location = new Point(16, 84), Size = new Size(46, 24), Checked = _soundOnDone };
        cardAdv.Controls.Add(soundDone);
        Lbl(cardAdv, "处理完成后播放提示音", 78, 84, 300, 24, 9f, false, Theme.Text);

        var livePreview = new ToggleSwitch { Location = new Point(16, 116), Size = new Size(46, 24), Checked = _livePreview };
        cardAdv.Controls.Add(livePreview);
        Lbl(cardAdv, "处理时实时预览帧画面（测试，略增开销）", 78, 116, 380, 24, 9f, false, Theme.Text);

        var logBtn = new ModernButton
        {
            Text = "打开日志目录",
            Location = new Point(16, 148),
            Size = new Size(150, 28),
            Kind = ModernButton.ButtonKind.Secondary
        };
        logBtn.Click += (s, e) =>
        {
            try
            {
                string dir = Path.GetDirectoryName(FfmpegService.LastLogPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
            catch (Exception ex) { MessageBox.Show(this, "无法打开日志目录：\n" + ex.Message, "提示"); }
        };
        cardAdv.Controls.Add(logBtn);

        // ---------- 关于卡片 ----------
        var cardAbout = new RoundedPanel { Location = new Point(20, 706), Size = new Size(480, 84) };
        content.Controls.Add(cardAbout);
        Lbl(cardAbout, AppTitleVersion, 16, 12, 300, 22, 9.6f, true, Theme.Text);
        Lbl(cardAbout, "100% 本地处理 · 视频不上传 · 动态模糊 / 4K / 120 帧 / HDR", 16, 38, 440, 20, 8.4f, false, Theme.SubText);

        var updateBtn = new ModernButton
        {
            Text = "检查更新",
            Location = new Point(376, 9),
            Size = new Size(88, 26),
            Kind = ModernButton.ButtonKind.Secondary
        };
        updateBtn.Click += async (s, e) => await CheckUpdateInteractiveAsync();
        cardAbout.Controls.Add(updateBtn);
        // 底部留白占位，保证滚到底有白边
        var spacer = new Panel { Location = new Point(20, 806), Size = new Size(480, 24), BackColor = Theme.Bg };
        content.Controls.Add(spacer);

        var closeBtn = new ModernButton
        {
            Text = "关闭",
            Location = new Point(406, 14),
            Size = new Size(74, 28),
            Kind = ModernButton.ButtonKind.Primary
        };
        closeBtn.Click += (s, e) => dlg.Close();
        bottomPanel.Controls.Add(closeBtn);

        var clearBtn = new ModernButton
        {
            Text = "立即清理临时文件",
            Location = new Point(20, 14),
            Size = new Size(150, 28),
            Kind = ModernButton.ButtonKind.Secondary
        };
        clearBtn.Click += (s, e) => ClearTempFiles();
        bottomPanel.Controls.Add(clearBtn);

        var updSetBtn = new ModernButton
        {
            Text = "更新设置",
            Location = new Point(186, 14),
            Size = new Size(96, 28),
            Kind = ModernButton.ButtonKind.Secondary
        };
        updSetBtn.Click += (s, e) => ShowUpdateSettingsDialog();
        bottomPanel.Controls.Add(updSetBtn);

        // 一键恢复出厂设置：删掉 settings.ini 后重启，等于第一次打开工坊
        var resetBtn = new ModernButton
        {
            Text = "恢复默认",
            Location = new Point(290, 14),
            Size = new Size(104, 28),
            Kind = ModernButton.ButtonKind.Secondary
        };
        bool skipSaveOnClose = false;
        resetBtn.Click += (s, e) =>
        {
            if (ResetAllSettings())
            {
                // 参数已全部回默认，设置框里旧控件还是旧值，关窗时不能再拿它们覆盖回去
                skipSaveOnClose = true;
                dlg.Close();
            }
        };
        bottomPanel.Controls.Add(resetBtn);

        dlg.FormClosing += (s, e) =>
        {
            if (skipSaveOnClose) return;
            _remember = remember.Checked;
            _cleanTempOnExit = cleanExit.Checked;
            _openFolderOnDone = openDone.Checked;
            _soundOnDone = soundDone.Checked;
            _threadIdx = threadPicker.SelectedIndex;
            _livePreview = livePreview.Checked;
            // 主界面正在用「自定义片段」时，设置框里的范围下拉只到前 30 秒，不能把它覆盖回预设，
            // 否则设好的起止时间会被绕过。保留当前选择，只在选了预设档时才同步。
            if (!IsCustomRange) _rangePicker.SelectedIndex = rangeDefault.SelectedIndex;
            ApplyAccent();
            SaveSettings();
        };
        dlg.ShowDialog(this);
    }

    /// <summary>
    /// 把每个参数拉回出厂值（与第一次打开工坊完全一致），并立刻重写 settings.ini。
    /// 成片和临时文件都不动，只清参数。
    /// </summary>
    private void ApplyFactoryDefaults()
    {
        _tglBlur.Checked = true;
        _blurMode.SelectedIndex = 0;
        _blurSlider.Value = 60;
        _angleSlider.Value = 0;

        _tglUpscale.Checked = true;
        _sizePicker.SelectedIndex = 1;   // 4K（0 是 8K）
        _sharpSlider.Value = 55;

        _tglFps.Checked = true;
        _customFps = 0;
        _fpsWarnIgnored = false;
        _fpsPicker.SetItems(FpsItems());
        _fpsPicker.SelectedIndex = 2;
        _fpsQualityPicker.SelectedIndex = 2;
        _grayPicker.SelectedIndex = 0;

        _codecPicker.SelectedIndex = 0;
        _accelPicker.SelectedIndex = 0;
        _qualityPicker.SelectedIndex = 0;
        _hdrPicker.SelectedIndex = 1;

        _rangePicker.SelectedIndex = 1;
        _lastPresetIndex = 1;
        _customStart = 0;
        _customEnd = 0;

        _bitratePicker.SelectedIndex = 0;
        _audioPicker.SelectedIndex = 0;
        _formatPicker.SelectedIndex = 0;

        _audioPreset = 0;
        _audioVolume = 50;
        _audioDen = 0;
        _audioBass = 50;
        _audioTreble = 50;
        _audioComp = 0;
        _audioLoud = 50;

        _rotIdx = 0; _flipH = false; _flipV = false; _cropPct = 100; _speedPct = 100; _reverse = false;
        _clips = new List<ClipSegment>();

        _subtitleText = ""; _subtitleSize = 24; _subtitleColor = 0; _subtitlePos = 3;
        _watermarkPath = ""; _watermarkScalePct = 20; _watermarkPos = 1; _watermarkOpacity = 85;

        _remember = true;
        _cleanTempOnExit = true;
        _openFolderOnDone = false;
        _soundOnDone = true;
        _threadIdx = 0;
        _livePreview = false;
        _autoUpdateCheck = true;
        Updater.Kind = UpdateKind.Gitee;
        Updater.Repo = "liyuanzhi520/VideoStudio";
        Updater.DownloadPage = "https://gitee.com/liyuanzhi520/VideoStudio/releases";

        _accentIdx = 0;
        Theme.Accent = Theme.AccentChoices[0];
        ApplyAccent();

        _outNameBox.Text = "";
        _outDirBox.Text = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    }

    private bool ResetAllSettings()
    {
        var r = MessageBox.Show(this,
            "把工坊的全部设置恢复成默认值？\n\n" +
            "会清空已保存的参数（动态模糊 / 4K / 帧率 / 音频 / 码率 / 输出目录 / 外观等），\n" +
            "已经做好的成片和临时文件不受影响。",
            "恢复默认设置", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.Yes) return false;

        try
        {
            ApplyFactoryDefaults();
            try { if (File.Exists(SettingsPath)) File.Delete(SettingsPath); } catch { }
            SaveSettings();
            UpdateAllUi();
            UpdateSummary();
            UpdateBlurLabels();
            UpdateSharpLabel();
            UpdateCanvasLabel();
            UpdateFpsInfo();
            UpdateHdrUi();
            SetStatus("已恢复默认设置", Theme.Good);
            MessageBox.Show(this, "全部设置已恢复默认。", "恢复默认设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "恢复默认失败：\n\n" + ex.Message, "恢复默认设置", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void DisposeThumb()
    {
        _preview.Image = null;
        if (_thumb != null)
        {
            try { _thumb.Dispose(); } catch { }
            _thumb = null;
        }
    }

    private async Task LoadVideoAsync(string path)
    {
        if (_processing) return;
        int token = ++_loadToken;
        _info = null;
        _lastOutputPath = null;
        _clips = new List<ClipSegment>();
        _openBtn.Visible = false;
        _preview.Image = null;
        DisposeThumb();
        _preview.Invalidate();
        _fileNameLabel.Text = "正在读取视频信息…";
        _infoLabel.Text = Path.GetFileName(path);
        _progress.Value = 0;
        _startBtn.Enabled = false;
        SetStatus("正在读取视频信息…", Theme.SubText);
        UpdateCanvasLabel();
        UpdateFpsInfo();
        UpdateSummary();

        try
        {
            var engine = await GetEngineAsync();
            VideoInfo info;
            _m4sAudioPath = "";
            if (FfmpegService.IsM4sInput(path))
            {
                var m4s = await ResolveM4sAsync(engine.Ffmpeg, path);
                if (token != _loadToken) return;
                info = m4s.Info;
                _m4sAudioPath = m4s.AudioPath ?? "";
            }
            else
            {
                info = await Task.Run(() => FfmpegService.ProbeAsync(engine.Ffmpeg, path));
                if (token != _loadToken) return;
            }
            _info = info;
            _customEnd = Math.Min(_customEnd, info.Duration);
            _customStart = Math.Min(_customStart, Math.Max(0, info.Duration - 1));
            if (IsCustomRange && _customEnd <= _customStart) { _customStart = 0; _customEnd = info.Duration; }
            _fileNameLabel.Text = info.FileName;
            string audioText = info.HasAudio ? "含音频" : "无音频";
            if (FfmpegService.IsM4sInput(info.Path))
                audioText = string.IsNullOrEmpty(_m4sAudioPath)
                    ? "m4s 分片（同目录没找到音频分片，只能出画面）"
                    : "m4s 分片（已自动配上声音 " + Path.GetFileName(_m4sAudioPath) + "）";
            string hdrTag = info.IsHdr ? "  ·  HDR 源" : "";
            _infoLabel.Text = $"{info.ResolutionText}  ·  {info.FpsText}  ·  {info.DurationText}  ·  {info.Codec}  ·  {info.SizeText}  ·  {audioText}{hdrTag}";
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) _outDirBox.Text = dir;
            UpdateCanvasLabel();
            UpdateFpsInfo();
            UpdateBlurLabels();
            UpdateSummary();
            SetStatus("就绪 · 点击「开始处理」", Theme.SubText);
            _tipLabel.Text = DefaultTip;
            _ = LoadThumbnailAsync(info.Path, info, token);
        }
        catch (Exception ex)
        {
            if (token != _loadToken) return;
            _info = null;
            _fileNameLabel.Text = "读取失败，请重新选择视频";
            _infoLabel.Text = ex.Message;
            SetStatus("读取视频失败", Theme.Danger);
            MessageBox.Show(this, "无法读取这个视频：\n\n" + ex.Message, "读取失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            if (token == _loadToken)
            {
                _startBtn.Enabled = _ready && _info != null;
                UpdateCanvasLabel();
                UpdateFpsInfo();
                UpdateSummary();
            }
        }
    }

    // B站缓存的 m4s 分片：画面和声音是两个文件（video.m4s / audio.m4s），同一目录里自动配成一对。
    // 不管用户选中的是哪个，都统一成「视频分片当主输入 + 音频分片另存一路」。
    private async Task<(string AudioPath, VideoInfo Info)> ResolveM4sAsync(string ffmpeg, string path)
    {
        string self = Path.GetFullPath(path);
        bool selfIsAudio = await FfmpegService.IsAudioOnlyM4sAsync(ffmpeg, path);
        string audioPath = selfIsAudio ? path : "";
        VideoInfo useInfo = null;
        if (!selfIsAudio) useInfo = await Task.Run(() => FfmpegService.ProbeAsync(ffmpeg, path));
        string dir = Path.GetDirectoryName(path) ?? "";
        string[] siblings;
        try { siblings = Directory.Exists(dir) ? Directory.GetFiles(dir, "*.m4s") : Array.Empty<string>(); }
        catch { siblings = Array.Empty<string>(); }
        var ordered = siblings
            .Where(p => !string.Equals(Path.GetFullPath(p), self, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p =>
            {
                string n = Path.GetFileName(p).ToLowerInvariant();
                if (selfIsAudio) return n == "video.m4s" ? 0 : 1;
                return n == "audio.m4s" ? 0 : 1;
            })
            .ToArray();
        foreach (var f in ordered)
        {
            if (selfIsAudio)
            {
                try
                {
                    var fi = await Task.Run(() => FfmpegService.ProbeAsync(ffmpeg, f));
                    if (fi.Width >= 2)
                    {
                        useInfo = fi;
                        useInfo.HasAudio = true;   // 声音来自用户选中的音频分片
                        audioPath = self;
                        break;
                    }
                }
                catch { }
            }
            else if (await FfmpegService.IsAudioOnlyM4sAsync(ffmpeg, f))
            {
                audioPath = f;
                useInfo.HasAudio = true;
                break;
            }
        }
        if (useInfo == null)
            throw new InvalidOperationException("这是 B站缓存的音频 m4s（只有声音），同目录里没找到对应的视频 m4s。");
        return (audioPath, useInfo);
    }

    private async Task LoadThumbnailAsync(string path, VideoInfo info, int token)
    {
        try
        {
            string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
            Directory.CreateDirectory(dir);
            string outPath = Path.Combine(dir, "thumb_" + Guid.NewGuid().ToString("N") + ".jpg");
            double seek = info.Duration > 2 ? Math.Min(2.0, info.Duration * 0.15) : 0;
            bool ok = await Task.Run(() => FfmpegService.ExtractThumbnailAsync(_ffmpegPath, path, outPath, seek));
            if (!ok || token != _loadToken || !File.Exists(outPath))
            {
                try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
                return;
            }
            Image bmp;
            using (var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var tmp = Image.FromStream(fs))
            {
                bmp = new Bitmap(tmp);
            }
            try { File.Delete(outPath); } catch { }
            if (token != _loadToken) { bmp.Dispose(); return; }
            DisposeThumb();
            _thumb = bmp;
            _preview.Image = _thumb;
            _preview.Invalidate();
        }
        catch { }
    }

    private async void PreviewFrameAt(double seconds)
    {
        if (!_livePreview || !_processing || _info == null) return;
        if (Math.Abs(seconds - _lastPreviewSeek) < 1.0) return;
        _lastPreviewSeek = seconds;
        string path = _info.Path;
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
        Directory.CreateDirectory(dir);
        string outPath = Path.Combine(dir, "live_" + Guid.NewGuid().ToString("N") + ".jpg");
        bool ok = await Task.Run(() => FfmpegService.ExtractThumbnailAsync(_ffmpegPath, path, outPath, seconds));
        if (!ok || !_processing) { try { if (File.Exists(outPath)) File.Delete(outPath); } catch { } return; }
        Image bmp;
        try
        {
            using (var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var tmp = Image.FromStream(fs))
                bmp = new Bitmap(tmp);
            try { File.Delete(outPath); } catch { }
        }
        catch { return; }
        PostUi(() =>
        {
            if (!_processing) { bmp.Dispose(); return; }
            var old = _preview.Image;
            _preview.Image = bmp;
            _preview.Invalidate();
            if (old != null) old.Dispose();
        });
    }


    private void EnableDropRecursive(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += OnDragEnter;
        control.DragOver += OnDragOver;
        control.DragLeave += OnDragLeave;
        control.DragDrop += OnDragDrop;
        foreach (Control child in control.Controls) EnableDropRecursive(child);
    }

    private bool TryGetDropFile(DragEventArgs e, out string file)
    {
        file = null;
        if (_processing) return false;
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return false;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return false;
        if (!File.Exists(files[0])) return false;
        file = files[0];
        return true;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (TryGetDropFile(e, out _))
        {
            e.Effect = DragDropEffects.Copy;
            _preview.IsDragOver = true;
        }
        else e.Effect = DragDropEffects.None;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (TryGetDropFile(e, out _))
        {
            e.Effect = DragDropEffects.Copy;
            if (!_preview.IsDragOver) _preview.IsDragOver = true;
        }
        else e.Effect = DragDropEffects.None;
    }

    private void OnDragLeave(object sender, EventArgs e)
    {
        _preview.IsDragOver = false;
    }

    private void OnDragDrop(object sender, DragEventArgs e)
    {
        _preview.IsDragOver = false;
        if (_processing)
        {
            // 处理中换片会让界面信息和正在跑的任务对不上，直接拦住
            SetStatus("正在处理，等这次结束再换视频", Theme.Warn);
            return;
        }
        if (TryGetDropFile(e, out string file))
        {
            _ = LoadVideoAsync(file);
        }
    }

    // ------------------------------------------------------------------ processing

    private ProcessOptions BuildOptions(string outDir)
    {
        GetTargetSize(out int tw, out int th);
        HdrMode hdr = (HdrMode)Math.Clamp(_hdrPicker.SelectedIndex, 0, 3);
        bool hdr10 = hdr == HdrMode.Hdr10;
        var o = new ProcessOptions
        {
            InputPath = _info.Path,
            Info = _info,
            M4sAudioPath = _m4sAudioPath ?? "",
            Blur = !_tglBlur.Checked ? BlurMode.Off : (_blurMode.SelectedIndex == 1 ? BlurMode.Directional : BlurMode.Temporal),
            BlurStrength = _blurSlider.Value,
            BlurAngle = _angleSlider.Value,
            Upscale = _tglUpscale.Checked,
            TargetWidth = tw,
            TargetHeight = th,
            Sharpness = _sharpSlider.Value,
            FpsEnabled = _tglFps.Checked,
            TargetFps = TargetFps,
            FpsQuality = (FpsQuality)Math.Clamp(_fpsQualityPicker.SelectedIndex, 0, 2),
            GrayStyle = (GrayStyle)Math.Clamp(_grayPicker.SelectedIndex, 0, 6),
            Codec = hdr10 ? EncodeCodec.HEVC : (_codecPicker.SelectedIndex == 1 ? EncodeCodec.HEVC : EncodeCodec.H264),
            OutputFormat = FfmpegService.IsM4sInput(_info.Path) ? OutFormat.Mp4 : FormatFromIndex(_formatPicker.SelectedIndex),
            Accel = _accelPicker.SelectedIndex switch
            {
                1 => AccelMode.Cpu,
                2 => AccelMode.Qsv,
                3 => AccelMode.Nvenc,
                4 => AccelMode.Amf,
                _ => AccelMode.Auto
            },
            AvailableHw = new HashSet<string>(_availableHw, StringComparer.OrdinalIgnoreCase),
            Quality = (QualityPreset)Math.Clamp(_qualityPicker.SelectedIndex, 0, 2),
            Hdr = hdr,
            VideoBitrateKbps = BitrateValues[Math.Clamp(_bitratePicker.SelectedIndex, 0, BitrateValues.Length - 1)],
            Audio = (AudioMode)Math.Clamp(_audioPicker.SelectedIndex, 0, 6),
            AudioPreset = _audioPreset,
            AudioVolume = _audioVolume,
            AudioDenoise = _audioDen,
            AudioBass = _audioBass,
            AudioTreble = _audioTreble,
            AudioCompress = _audioComp,
            AudioLoudness = _audioLoud,
            StartSeconds = IsCustomRange ? _customStart : 0,
            LimitSeconds = RangeSeconds,
            Rotation = new[] { 0, 90, 180, 270 }[Math.Clamp(_rotIdx, 0, 3)],
            FlipH = _flipH,
            FlipV = _flipV,
            CropScale = _cropPct / 100.0,
            Speed = _speedPct / 100.0,
            Reverse = _reverse,
            Clips = _clips != null ? _clips.Select(c => new ClipSegment { Start = c.Start, End = c.End }).ToList() : new List<ClipSegment>(),
            SubtitleText = _subtitleText,
            SubtitleSize = _subtitleSize,
            SubtitleColor = SubColorName(_subtitleColor),
            SubtitlePos = _subtitlePos,
            WatermarkPath = File.Exists(_watermarkPath) ? _watermarkPath : "",
            WatermarkScale = _watermarkScalePct / 100.0,
            WatermarkPos = _watermarkPos,
            WatermarkOpacity = _watermarkOpacity / 100.0,
            Threads = ThreadChoices[Math.Clamp(_threadIdx, 0, ThreadChoices.Length - 1)],
            OutputDirectory = outDir
        };
        return o;
    }

    private async Task StartProcessingAsync()
    {
        if (_processing) return;
        if (_info == null)
        {
            MessageBox.Show(this, "请先选择一个视频（点击左侧预览框，或把视频文件拖进窗口）。", "还没有视频", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        bool isM4s = FfmpegService.IsM4sInput(_info.Path);
        bool anyFeature = _tglBlur.Checked || _tglUpscale.Checked || _tglFps.Checked
            || _grayPicker.SelectedIndex > 0 || _hdrPicker.SelectedIndex > 0
            || _audioPicker.SelectedIndex > 0 || _audioPreset > 0
            || _rotIdx != 0 || _flipH || _flipV || _cropPct < 100 || _speedPct != 100 || _reverse
            || (_clips != null && _clips.Count > 0)
            || !string.IsNullOrWhiteSpace(_subtitleText) || !string.IsNullOrWhiteSpace(_watermarkPath)
            || _formatPicker.SelectedIndex != 0;
        if (!isM4s && !anyFeature)
        {
            MessageBox.Show(this, "请至少开启一项功能：动态模糊、4K 超清重制、高帧率超分、黑白风格、HDR 或音频/剪辑效果。", "未开启功能", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        bool m4sHasEffects = isM4s && (_grayPicker.SelectedIndex > 0
            || (_tglBlur.Checked && _blurSlider.Value > 0)
            || _tglUpscale.Checked || _tglFps.Checked || _hdrPicker.SelectedIndex > 0
            || _audioPicker.SelectedIndex > 0 || _audioPreset > 0 || _audioVolume != 50
            || RangeSeconds > 0.01 || (IsCustomRange && _customStart > 0.01)
            || _rotIdx != 0 || _flipH || _flipV || _cropPct < 100 || _speedPct != 100 || _reverse
            || (_clips != null && _clips.Count > 0)
            || !string.IsNullOrWhiteSpace(_subtitleText) || !string.IsNullOrWhiteSpace(_watermarkPath));

        string outDir = _outDirBox.Text.Trim();
        if (string.IsNullOrEmpty(outDir)) outDir = Path.GetDirectoryName(_info.Path) ?? Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        try
        {
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "输出文件夹无效或无法创建：\n\n" + ex.Message, "输出文件夹", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // 先置忙，避免等待引擎的间隙里双击"开始"同时进两个任务、往同一个输出路径写
        _processing = true;
        EngineState engine;
        try
        {
            engine = await GetEngineAsync();
        }
        catch (Exception ex)
        {
            _processing = false;
            MessageBox.Show(this, "处理引擎不可用：\n\n" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var o = BuildOptions(outDir);
        o.OutputPath = FfmpegService.BuildOutputPath(o);
        if (isM4s && !m4sHasEffects)
        {
            // m4s 纯合成：文件名就叫「原片段名_合成.mp4」，不带效果标签（它只做原样合成，不跑效果）
            string mstem = Path.GetFileNameWithoutExtension(o.InputPath);
            if (string.IsNullOrEmpty(mstem)) mstem = "视频";
            string mcand = Path.Combine(outDir, mstem + "_合成.mp4");
            int mn = 2;
            while (File.Exists(mcand)) { mcand = Path.Combine(outDir, mstem + "_合成_" + mn + ".mp4"); mn++; }
            o.OutputPath = mcand;
        }
        // 用户自定义文件名优先：只取名字主体，扩展名一律跟随输出格式，避免与编码容器不符
        string customName = Path.GetFileNameWithoutExtension(_outNameBox.Text.Trim());
        if (!string.IsNullOrWhiteSpace(customName))
        {
            foreach (char bad in Path.GetInvalidFileNameChars()) customName = customName.Replace(bad, '_');
            customName = customName.Trim();
            if (customName.Length > 0)
            {
                // 同名不覆盖：已存在就在后面加 _2、_3，避免把上次成片冲掉
                string ext = Path.GetExtension(o.OutputPath);
                string cand = Path.Combine(outDir, customName + ext);
                int n = 2;
                while (File.Exists(cand))
                {
                    cand = Path.Combine(outDir, customName + "_" + n + ext);
                    n++;
                }
                o.OutputPath = cand;
            }
        }
        if (string.Equals(Path.GetFullPath(o.OutputPath), Path.GetFullPath(o.InputPath), StringComparison.OrdinalIgnoreCase))
        {
            o.OutputDirectory = outDir;
            // 扩展名必须跟着输出格式走（选 MP3 时不能写死 .mp4，否则播放器认不出）
            o.OutputPath = Path.Combine(outDir,
                Path.GetFileNameWithoutExtension(o.InputPath) + "_输出." + OutFormatExt.Ext(o.OutputFormat));
        }

        _lastOutputPath = null;
        _cts = new CancellationTokenSource();
        _runWatch.Restart();
        _etaLastSeconds = 0; _etaLastElapsed = 0; _etaSmoothedSpeed = 0; _etaLastChange = 0;
        _progress.Value = 0;
        _startBtn.Visible = false;
        _cancelBtn.Visible = true;
        _cancelBtn.Enabled = true;
        _openBtn.Visible = false;
        SetInputsEnabled(false);
        SetStatus("正在启动处理…", Theme.SubText);
        _tipLabel.Text = $"正在处理：{Path.GetFileName(o.InputPath)}  →  {Path.GetFileName(o.OutputPath)}";

        // 输出帧率：插帧后帧数变多但时长不变，用「已输出帧数 ÷ 输出帧率」可反推已处理时长
        double outFps = o.Info != null && o.Info.Fps > 0.1 ? o.Info.Fps : 30;
        if (o.FpsEnabled && o.TargetFps > outFps) outFps = o.TargetFps;
        if (outFps < 1) outFps = 30;

        var progressHandler = new Action<ProgressInfo>(p =>
        {
            if (IsDisposed) return;
            // 三个信号融合：ffmpeg 的 out_time、已输出帧数、已用时。
            // 单看 out_time 时，插帧/大片段编码阶段会长时间不动，界面就会一直"估算"。
            double frameSec = p.Frame > 0 ? p.Frame / outFps : 0;
            double done = Math.Max(p.Seconds, frameSec);
            double elapsed = _runWatch.Elapsed.TotalSeconds;

            if (p.Duration > 0.05)
            {
                double ratio = Math.Clamp(done / p.Duration, 0, 1);
                if (ratio >= 0.999 && !p.IsEnd) ratio = 0.999;
                // 用最近一段时间的平均处理速度估算剩余时间（指数平滑），避免速度抖动时 ETA 疯涨
                double ds = done - _etaLastSeconds;
                double dt = elapsed - _etaLastElapsed;
                if (dt > 0.05 && ds > 0.001)
                {
                    double inst = ds / dt;
                    if (inst > 0.0005 && inst < 100)
                    {
                        _etaSmoothedSpeed = _etaSmoothedSpeed <= 0 ? inst : _etaSmoothedSpeed * 0.75 + inst * 0.25;
                    }
                    _etaLastElapsed = elapsed;
                    _etaLastSeconds = done;
                    _etaLastChange = elapsed;
                }
                else if (_etaLastElapsed <= 0)
                {
                    _etaLastElapsed = elapsed;
                    _etaLastSeconds = done;
                }
                double remaining = Math.Max(0, p.Duration - done);
                double eta = (_etaSmoothedSpeed > 0.0005 && done > 0.05 && remaining > 0.01)
                    ? remaining / _etaSmoothedSpeed
                    : -1;
                if (eta > 0)
                {
                    double step = eta > 600 ? 30 : (eta > 60 ? 5 : 1);
                    eta = Math.Ceiling(eta / step) * step;
                }
                int pct = (int)Math.Round(ratio * 100);
                string sp = p.Speed > 0.01 ? $" · {p.Speed:0.00}x" : "";
                string etaText;
                if (eta >= 0) etaText = "预计剩余 " + Theme.FormatTime(eta);
                else if (_etaLastChange > 0 && elapsed - _etaLastChange > 8)
                    etaText = "已用 " + Theme.FormatTime(elapsed) + " · 大片段编码中，进度更新较慢";
                else etaText = "已用 " + Theme.FormatTime(elapsed) + " · 正在估算";
                string text = $"正在处理 {pct}% · {Theme.FormatTime(done)} / {Theme.FormatTime(p.Duration)}{sp} · {etaText}";
                PostUi(() =>
                {
                    if (!_processing) return;
                    _progress.Value = (float)ratio;
                    _statusLabel.Text = text;
                    _statusLabel.ForeColor = Theme.SubText;
                    if (_livePreview) PreviewFrameAt(done);
                });
            }
            else
            {
                string sp = p.Speed > 0.01 ? $" · {p.Speed:0.00}x" : "";
                string text = $"正在处理 · 已输出 {Theme.FormatTime(done)} · 已用 {Theme.FormatTime(elapsed)}{sp}";
                PostUi(() =>
                {
                    if (!_processing) return;
                    _statusLabel.Text = text;
                    _statusLabel.ForeColor = Theme.SubText;
                });
            }
        });

        Action<string> logHandler = s => { };

        try
        {
            var result = await Task.Run(() => FfmpegService.RunAsync(engine.Ffmpeg, o, engine.Qsv, progressHandler, logHandler, _cts.Token));
            _runWatch.Stop();
            _lastOutputPath = result.OutputPath;
            _progress.Value = 1f;
            string mode = result.RetriedCpu ? "CPU 重试" : (result.UsedQsv ? "硬件加速" : "CPU");
            SetStatus($"处理完成 · 用时 {Theme.FormatTime(result.Elapsed.TotalSeconds)} · {mode} · 点击右侧「打开文件夹」查看", Theme.Good);
            _tipLabel.Text = "输出文件：" + result.OutputPath;
            if (_soundOnDone) System.Media.SystemSounds.Asterisk.Play();
        }
        catch (OperationCanceledException)
        {
            _runWatch.Stop();
            _progress.Value = 0;
            SetStatus("已取消处理，未完成的输出文件已清理。", Theme.Warn);
            _tipLabel.Text = DefaultTip;
        }
        catch (Exception ex)
        {
            _runWatch.Stop();
            SetStatus("处理失败 · 请查看错误提示", Theme.Danger);
            _tipLabel.Text = DefaultTip;
            string msg = ex.Message.Length > 1400 ? ex.Message.Substring(0, 1400) + "…" : ex.Message;
            MessageBox.Show(this, "视频处理失败：\n\n" + msg + "\n\n详细日志已保存到：\n" + FfmpegService.LastLogPath,
                "处理失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _runWatch.Stop();
            _processing = false;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
            SetInputsEnabled(true);
            _cancelBtn.Visible = false;
            _startBtn.Visible = true;
            _startBtn.Enabled = _ready && _info != null;
            _openBtn.Visible = !string.IsNullOrEmpty(_lastOutputPath) && File.Exists(_lastOutputPath);
            if (_openFolderOnDone && !string.IsNullOrEmpty(_lastOutputPath) && File.Exists(_lastOutputPath))
                OpenOutputFolder();
            UpdateSummary();
            if (_toTray && _tray != null)
            {
                _tray.BalloonTipTitle = AppTitle;
                _tray.BalloonTipText = string.IsNullOrEmpty(_lastOutputPath) ? "后台任务已结束" : "处理完成，点托盘图标查看";
                _tray.ShowBalloonTip(3000);
            }
        }
    }

    private void PostUi(Action action)
    {
        try
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch { }
    }

    private void OpenOutputFolder()
    {
        try
        {
            if (!string.IsNullOrEmpty(_lastOutputPath) && File.Exists(_lastOutputPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{_lastOutputPath}\"") { UseShellExecute = true });
            }
            else
            {
                string dir = _outDirBox.Text.Trim();
                if (Directory.Exists(dir)) Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开文件夹：\n" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private static string SettingsPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VideoStudio", "settings.ini");

    // 配置是「一行一个 key=value」。字幕里打回车、路径里带反斜杠都会把行结构弄坏，
    // 存取时统一转义成 \n 和 \\，读回来再还原。
    private static string Esc(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("\\", "\\\\").Replace("\r", "").Replace("\n", "\\n");
    }

    private static string Unesc(string s)
    {
        if (string.IsNullOrEmpty(s) || s.IndexOf('\\') < 0) return s ?? "";
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char nx = s[i + 1];
                if (nx == 'n') { sb.Append('\n'); i++; continue; }
                if (nx == '\\') { sb.Append('\\'); i++; continue; }
            }
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return;
            _loadingSettings = true;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in File.ReadAllLines(SettingsPath))
            {
                int eq = line.IndexOf('=');
                if (eq > 0) map[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }
            bool Bool(string k, bool def) => map.TryGetValue(k, out var v) && bool.TryParse(v, out var b) ? b : def;
            int Int(string k, int def, int min, int max) => map.TryGetValue(k, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max ? n : def;
            string Str(string k, string def) => map.TryGetValue(k, out var v) ? v : def;

            _tglBlur.Checked = Bool("blurOn", true);
            _blurMode.SelectedIndex = Int("blurMode", _blurMode.SelectedIndex, 0, 1);
            _blurSlider.Value = Int("blurStrength", _blurSlider.Value, _blurSlider.Minimum, _blurSlider.Maximum);
            _angleSlider.Value = Int("blurAngle", _angleSlider.Value, _angleSlider.Minimum, _angleSlider.Maximum);
            _tglUpscale.Checked = Bool("upOn", true);
            // 1.89 起把 8K 插到第一位：老配置的 0/1/2（4K/2K/1080P）要 +1，不然会被当成 8K
            int sizeIdx = Int("sizeIdx", 1, 0, 3);
            if (!map.ContainsKey("sizemap2") && map.ContainsKey("sizeidx")) sizeIdx = Math.Min(3, sizeIdx + 1);
            _sizePicker.SelectedIndex = sizeIdx;
            _sharpSlider.Value = Int("sharp", _sharpSlider.Value, _sharpSlider.Minimum, _sharpSlider.Maximum);
            _tglFps.Checked = Bool("fpsOn", true);
            _grayPicker.SelectedIndex = Int("grayStyle", Bool("grayOn", false) ? 1 : 0, 0, 6);
            _fpsPicker.SetItems(FpsItems());
            _customFps = Int("customFps", _customFps, 1, 500);
            _fpsWarnIgnored = Bool("fpsWarnIgnored", false);
            _fpsPicker.SetItems(FpsItems());
            _fpsPicker.SelectedIndex = Int("fpsIdx", _fpsPicker.SelectedIndex, 0, 7);
            _fpsQualityPicker.SelectedIndex = Int("fpsqIdx", _fpsQualityPicker.SelectedIndex, 0, 2);
            _codecPicker.SelectedIndex = Int("codecIdx", _codecPicker.SelectedIndex, 0, 1);
            _accelPicker.SelectedIndex = Int("accelIdx", _accelPicker.SelectedIndex, 0, 4);
            _qualityPicker.SelectedIndex = Int("qualityIdx", _qualityPicker.SelectedIndex, 0, 2);
            _rangePicker.SelectedIndex = Int("rangeIdx", _rangePicker.SelectedIndex, 0, RangeCustomIndex);
            double Dbl(string k, double def) => map.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n >= 0 ? n : def;
            _customStart = Dbl("customStart", 0);
            _customEnd = Dbl("customEnd", 0);
            if (IsCustomRange) _lastPresetIndex = 0;
            _hdrPicker.SelectedIndex = Int("hdrIdx", _hdrPicker.SelectedIndex, 0, 3);
            _bitratePicker.SelectedIndex = Int("bitrateIdx", _bitratePicker.SelectedIndex, 0, BitrateValues.Length - 1);
            _audioPicker.SelectedIndex = Int("audioIdx", _audioPicker.SelectedIndex, 0, 6);
            _audioPreset = Int("audioPreset", _audioPreset, 0, 9);
            _audioVolume = Int("audioVolume", _audioVolume, 0, 100);
            _audioDen = Int("audioDen", _audioDen, 0, 100);
            _audioBass = Int("audioBass", _audioBass, 0, 100);
            _audioTreble = Int("audioTreble", _audioTreble, 0, 100);
            _audioComp = Int("audioComp", _audioComp, 0, 100);
            _audioLoud = Int("audioLoud", _audioLoud, 0, 100);
            _rotIdx = Int("rotIdx", _rotIdx, 0, 3);
            _flipH = Bool("flipH", false);
            _flipV = Bool("flipV", false);
            _cropPct = Int("cropPct", _cropPct, 60, 100);
            _speedPct = Int("speedPct", _speedPct, 50, 200);
            _reverse = Bool("reverse", false);
            _clips = new List<ClipSegment>();
            if (map.TryGetValue("clips", out var clipsSaved) && !string.IsNullOrWhiteSpace(clipsSaved))
            {
                foreach (var part in clipsSaved.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var ab = part.Split('-');
                    if (ab.Length == 2
                        && double.TryParse(ab[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double cs)
                        && double.TryParse(ab[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double ce)
                        && ce > cs)
                        _clips.Add(new ClipSegment { Start = cs, End = ce });
                }
            }
            _subtitleText = Unesc(Str("subtitleText", ""));
            _subtitleSize = Int("subtitleSize", _subtitleSize, 10, 120);
            _subtitleColor = Int("subtitleColor", _subtitleColor, 0, 5);
            _subtitlePos = Int("subtitlePos", _subtitlePos, 0, 4);
            _watermarkPath = Unesc(Str("watermarkPath", ""));
            _watermarkScalePct = Int("wmScale", _watermarkScalePct, 5, 60);
            _watermarkPos = Int("wmPos", _watermarkPos, 0, 4);
            _watermarkOpacity = Int("wmOpacity", _watermarkOpacity, 20, 100);
            _formatPicker.SelectedIndex = Int("formatIdx", 0, 0, 6);
            if (map.TryGetValue("outDir", out var od) && !string.IsNullOrWhiteSpace(od)) _outDirBox.Text = Unesc(od);
            if (map.TryGetValue("outName", out var onm)) _outNameBox.Text = Unesc(onm);
            _remember = Bool("remember", true);
            _accentIdx = Int("accentIdx", 0, 0, Theme.AccentChoices.Length - 1);
            _cleanTempOnExit = Bool("cleanTempExit", true);
            _openFolderOnDone = Bool("openFolderDone", false);
            _soundOnDone = Bool("soundDone", true);
            _threadIdx = Int("threadIdx", 0, 0, ThreadChoices.Length - 1);
            _livePreview = Bool("livePreview", false);
            _autoUpdateCheck = Bool("autoUpdate", true);
            Updater.Kind = (UpdateKind)Int("updateKind", (int)Updater.Kind, 0, 2);
            Updater.Repo = Str("updateRepo", Updater.Repo);
            Updater.DownloadPage = Str("updatePage", Updater.DownloadPage);
            // 旧配置迁移：以前默认指向 GitHub 的 douyalab/VideoStudio，那个仓库已不可用，
            // 自动切到 Gitee，用户不用自己去设置里改。
            if (Updater.Kind == UpdateKind.GitHub
                && (string.IsNullOrWhiteSpace(Updater.Repo)
                    || Updater.Repo.Equals("douyalab/VideoStudio", StringComparison.OrdinalIgnoreCase)
                    || Updater.Repo.Equals("douyalab/videostudio", StringComparison.OrdinalIgnoreCase)))
            {
                Updater.Kind = UpdateKind.Gitee;
                Updater.Repo = "liyuanzhi520/VideoStudio";
                if (string.IsNullOrWhiteSpace(Updater.DownloadPage))
                    Updater.DownloadPage = "https://gitee.com/liyuanzhi520/VideoStudio/releases";
            }
            ApplyAccent();
        }
        catch { }
        finally { _loadingSettings = false; }
    }

    private void ApplyAccent()
    {
        if (_accentIdx >= 0 && _accentIdx < Theme.AccentChoices.Length)
            Theme.Accent = Theme.AccentChoices[_accentIdx];
        ApplyThemeRecursive(this);
    }

    private static void ApplyThemeRecursive(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is ToggleSwitch ts) ts.OnColor = Theme.Accent;
            else if (c is AccentSlider sl) sl.AccentColor = Theme.Accent;
            c.Invalidate();
            ApplyThemeRecursive(c);
        }
    }

    private void SaveSettings()
    {
        try
        {
            var dir = Path.GetDirectoryName(SettingsPath);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            // 没勾「记住上次参数」时也要把 remember=False 本身记下来，否则下次启动又变回记住参数了；
            // 外观、更新源、清理临时文件这些偏好不属于处理参数，仍然要保留
            if (!_remember)
            {
                File.WriteAllLines(SettingsPath, new[]
                {
                    "remember=" + _remember,
                    "accentIdx=" + _accentIdx,
                    "cleanTempExit=" + _cleanTempOnExit,
                    "openFolderDone=" + _openFolderOnDone,
                    "soundDone=" + _soundOnDone,
                    "threadIdx=" + _threadIdx,
                    "livePreview=" + _livePreview,
                    "autoUpdate=" + _autoUpdateCheck,
                    "updateKind=" + (int)Updater.Kind,
                    "updateRepo=" + Updater.Repo,
                    "updatePage=" + Updater.DownloadPage
                });
                return;
            }
            var lines = new[]
            {
                "remember=" + _remember,
                "accentIdx=" + _accentIdx,
                "cleanTempExit=" + _cleanTempOnExit,
                "openFolderDone=" + _openFolderOnDone,
                "soundDone=" + _soundOnDone,
                "threadIdx=" + _threadIdx,
                "livePreview=" + _livePreview,
                "blurOn=" + _tglBlur.Checked,
                "blurMode=" + _blurMode.SelectedIndex,
                "blurStrength=" + _blurSlider.Value,
                "blurAngle=" + _angleSlider.Value,
                "upOn=" + _tglUpscale.Checked,
                "sizeIdx=" + _sizePicker.SelectedIndex,
                "sizeMap2=1",
                "sharp=" + _sharpSlider.Value,
                "fpsOn=" + _tglFps.Checked,
                "grayStyle=" + _grayPicker.SelectedIndex,
                "fpsIdx=" + _fpsPicker.SelectedIndex,
                "customFps=" + _customFps,
                "fpsWarnIgnored=" + _fpsWarnIgnored,
                "fpsqIdx=" + _fpsQualityPicker.SelectedIndex,
                "codecIdx=" + _codecPicker.SelectedIndex,
                "accelIdx=" + _accelPicker.SelectedIndex,
                "qualityIdx=" + _qualityPicker.SelectedIndex,
                "rangeIdx=" + _rangePicker.SelectedIndex,
                "customStart=" + _customStart.ToString("0.###", CultureInfo.InvariantCulture),
                "customEnd=" + _customEnd.ToString("0.###", CultureInfo.InvariantCulture),
                "hdrIdx=" + _hdrPicker.SelectedIndex,
                "bitrateIdx=" + _bitratePicker.SelectedIndex,
                "audioIdx=" + _audioPicker.SelectedIndex,
                "audioPreset=" + _audioPreset,
                "audioVolume=" + _audioVolume,
                "audioDen=" + _audioDen,
                "audioBass=" + _audioBass,
                "audioTreble=" + _audioTreble,
                "audioComp=" + _audioComp,
                "audioLoud=" + _audioLoud,
                "rotIdx=" + _rotIdx,
                "flipH=" + _flipH,
                "flipV=" + _flipV,
                "cropPct=" + _cropPct,
                "speedPct=" + _speedPct,
                "reverse=" + _reverse,
                "clips=" + string.Join(",", (_clips ?? new List<ClipSegment>()).Select(c =>
                    c.Start.ToString("0.###", CultureInfo.InvariantCulture) + "-" + c.End.ToString("0.###", CultureInfo.InvariantCulture))),
                "subtitleText=" + Esc(_subtitleText),
                "subtitleSize=" + _subtitleSize,
                "subtitleColor=" + _subtitleColor,
                "subtitlePos=" + _subtitlePos,
                "watermarkPath=" + Esc(_watermarkPath),
                "wmScale=" + _watermarkScalePct,
                "wmPos=" + _watermarkPos,
                "wmOpacity=" + _watermarkOpacity,
                "formatIdx=" + _formatPicker.SelectedIndex,
                "outDir=" + Esc(_outDirBox.Text.Trim()),
                "outName=" + Esc(_outNameBox.Text.Trim()),
                "autoUpdate=" + _autoUpdateCheck,
                "updateKind=" + (int)Updater.Kind,
                "updateRepo=" + Updater.Repo,
                "updatePage=" + Updater.DownloadPage
            };
            File.WriteAllLines(SettingsPath, lines);
        }
        catch { }
    }

    private void InitTray()
    {
        var menu = new ContextMenuStrip();
        var showItem = new ToolStripMenuItem("显示主窗口");
        showItem.Click += (s, e) => RestoreFromTray();
        var exitItem = new ToolStripMenuItem("退出（取消后台任务）");
        exitItem.Click += (s, e) => TrayExit();
        menu.Items.Add(showItem);
        menu.Items.Add(exitItem);

        _tray = new NotifyIcon
        {
            Text = AppTitle,
            Icon = Icon ?? SystemIcons.Application,
            ContextMenuStrip = menu,
            Visible = false
        };
        _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) RestoreFromTray(); };
        _tray.DoubleClick += (s, e) => RestoreFromTray();
        Application.ApplicationExit += (s, e) => { try { _tray.Dispose(); } catch { } };
    }

    private void HideToTray()
    {
        _toTray = true;
        _tray.Visible = true;
        _tray.BalloonTipTitle = AppTitle;
        _tray.BalloonTipText = "已最小化到托盘，视频在后台继续处理";
        _tray.ShowBalloonTip(2000);
        Hide();
    }

    private void RestoreFromTray()
    {
        _toTray = false;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        _tray.Visible = false;
    }

    private void TrayExit()
    {
        _realExit = true;
        if (_processing)
        {
            try { _cts?.Cancel(); } catch { }
            FfmpegService.AbortCurrentAndCleanup();
        }
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_processing && !_realExit)
        {
            var r = MessageBox.Show(this, "视频还在处理中。\n\n是最小化到托盘后台继续跑，还是退出并取消当前任务？", "正在处理",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
            if (r == DialogResult.Yes) { e.Cancel = true; HideToTray(); return; }
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            _realExit = true;
            try { _cts?.Cancel(); } catch { }
            FfmpegService.AbortCurrentAndCleanup();
        }
        SaveSettings();
        if (_cleanTempOnExit)
        {
            try
            {
                var td = Path.Combine(Path.GetTempPath(), "VideoStudio");
                if (Directory.Exists(td)) Directory.Delete(td, true);
            }
            catch { }
        }
        DisposeThumb();
        try { _tray.Dispose(); } catch { }
        base.OnFormClosing(e);
    }
}