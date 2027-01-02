using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VideoStudio;

/// <summary>「剪辑片段」窗口：参考开源剪辑工具做的轻量时间线剪辑——缩略图时间线、实时预览、片段保留/不要、撤销重做、截图。</summary>
public sealed class CutEditDialog : Form
{
    private sealed class Seg
    {
        public double Start, End;
        public bool Keep = true;
    }

    private readonly double _duration;
    private readonly double _fps;
    private readonly string _name;
    private readonly string _ffmpegPath;
    private readonly string _videoPath;
    private readonly List<Seg> _segs = new();
    private readonly Stack<List<Seg>> _undoStack = new();
    private readonly Stack<List<Seg>> _redoStack = new();

    private readonly PictureBox _preview;
    private readonly ClipTimeline _timeline;
    private readonly TextBox _timeBox;
    private readonly Label _posLabel, _resultLabel, _hint, _listTitle;
    private readonly Panel _list;
    private readonly ModernButton _splitBtn, _resetBtn, _playBtn, _snapBtn, _undoBtn, _redoBtn, _reverseBtn, _okBtn, _cancelBtn;

    private readonly System.Windows.Forms.Timer _seekTimer;
    private readonly System.Windows.Forms.Timer _playTimer;
    private readonly List<string> _playFrames = new();
    private readonly List<Bitmap> _timelineThumbs = new();
    private int _playIndex;
    private string _playDir = "";
    private string _thumbDir = "";
    private double _playhead;
    private bool _playing, _closing;
    private int _frameToken;
    private string _baseHint = "拖动时间线看画面；空格预览剪辑 · I 分割 · O 保留/不要 · C 截图 · Ctrl+Z 撤销";

    public List<ClipSegment> ResultClips { get; } = new();

    public CutEditDialog(string videoPath, double duration, IEnumerable<ClipSegment> existing, string ffmpegPath, double fps = 30)
    {
        _duration = Math.Max(0.1, duration);
        _fps = fps > 0.5 && fps < 500 ? fps : 30;
        _name = Path.GetFileName(videoPath ?? "");
        _videoPath = videoPath ?? "";
        _ffmpegPath = ffmpegPath ?? "";
        Text = "剪辑片段";
        ClientSize = new Size(920, 636);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.F(9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        KeyPreview = true;

        if (existing != null)
        {
            foreach (var c in existing)
            {
                double s = Math.Clamp(c.Start, 0, _duration);
                double e = Math.Clamp(c.End, 0, _duration);
                if (e - s > 0.05) _segs.Add(new Seg { Start = s, End = e, Keep = true });
            }
        }
        if (_segs.Count == 0) _segs.Add(new Seg { Start = 0, End = _duration, Keep = true });

        // 顶部标题栏
        var titleBar = new Panel { Location = new Point(0, 0), Size = new Size(920, 44), BackColor = Color.FromArgb(15, 21, 31) };
        Controls.Add(titleBar);
        var accentBar = new Panel { Location = new Point(24, 12), Size = new Size(4, 20), BackColor = Theme.Accent };
        titleBar.Controls.Add(accentBar);
        var title = new Label
        {
            Text = "剪辑片段", AutoSize = false, Location = new Point(36, 9), Size = new Size(160, 26),
            Font = Theme.F(12f, true), ForeColor = Theme.Text, BackColor = titleBar.BackColor,
            TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
        };
        titleBar.Controls.Add(title);
        var info = new Label
        {
            Text = $"{_name} · 原片 {Clock(_duration)} · {_fps:0.##} 帧/秒",
            AutoSize = false, Location = new Point(220, 9), Size = new Size(676, 26),
            Font = Theme.F(8.8f, false), ForeColor = Theme.SubText, BackColor = titleBar.BackColor,
            TextAlign = ContentAlignment.MiddleRight, UseMnemonic = false, AutoEllipsis = true
        };
        titleBar.Controls.Add(info);

        // 预览框（带细边框）
        var previewFrame = new Panel { Location = new Point(24, 54), Size = new Size(552, 310), BackColor = Color.Black };
        Controls.Add(previewFrame);
        _preview = new PictureBox
        {
            Location = new Point(1, 1),
            Size = new Size(550, 308),
            BackColor = Color.Black,
            SizeMode = PictureBoxSizeMode.Zoom
        };
        previewFrame.Controls.Add(_preview);

        // 时间线：缩略图 + 保留/不要色块 + 可拖动播放头
        _timeline = new ClipTimeline
        {
            Location = new Point(24, 372),
            Size = new Size(552, 92),
            Duration = _duration,
            Playhead = 0
        };
        Controls.Add(_timeline);
        _timeline.SeekRequested += t => SeekTo(t);

        // 时间与操作栏
        _posLabel = MakeLabel("00:00 / " + Clock(_duration), 24, 472, 122, 28, 9.2f, true, Theme.Text, ContentAlignment.MiddleLeft);
        _timeBox = new TextBox
        {
            Location = new Point(150, 475),
            Size = new Size(80, 26),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Input,
            ForeColor = Theme.Text,
            Font = Theme.F(9.2f, true),
            TextAlign = HorizontalAlignment.Center,
            Text = FineClock(0)
        };
        Controls.Add(_timeBox);
        var jumpBtn = MakeBtn("跳到", 234, 472, 48, 28, ModernButton.ButtonKind.Secondary, 8.4f);
        jumpBtn.Click += (s, e) => JumpFromTimeBox();
        _timeBox.KeyDown += (s, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                JumpFromTimeBox();
            }
        };
        _timeBox.Leave += (s, e) =>
        {
            // 只在填了无效内容时还原；填了有效时间要保留，点「跳到」按钮前会先触发 Leave，不能在这里冲掉
            if (!IsDisposed && !TryParseTime(_timeBox.Text, out _)) _timeBox.Text = FineClock(_playhead);
        };

        var stepMinus1 = MakeBtn("-1秒", 286, 472, 42, 28, ModernButton.ButtonKind.Secondary, 8.2f);
        var stepMinus01 = MakeBtn("-0.1秒", 332, 472, 50, 28, ModernButton.ButtonKind.Secondary, 8.2f);
        var stepPlus01 = MakeBtn("+0.1秒", 386, 472, 50, 28, ModernButton.ButtonKind.Secondary, 8.2f);
        var stepPlus1 = MakeBtn("+1秒", 440, 472, 42, 28, ModernButton.ButtonKind.Secondary, 8.2f);
        stepMinus1.Click += (s, e) => SeekTo(_playhead - 1);
        stepMinus01.Click += (s, e) => SeekTo(_playhead - 0.1);
        stepPlus01.Click += (s, e) => SeekTo(_playhead + 0.1);
        stepPlus1.Click += (s, e) => SeekTo(_playhead + 1);
        _snapBtn = MakeBtn("保存画面", 490, 472, 86, 28, ModernButton.ButtonKind.Secondary, 8.4f);
        _snapBtn.Click += async (s, e) => await SaveSnapshotAsync();

        // 预览播放 + 提示
        _playBtn = MakeBtn("▶ 播放剪辑预览", 24, 508, 148, 34, ModernButton.ButtonKind.Primary, 9f);
        _playBtn.Click += async (s, e) => await TogglePlayPreviewAsync();
        _hint = MakeLabel(_baseHint, 178, 508, 398, 34, 8.2f, false, Theme.SubText, ContentAlignment.MiddleLeft);
        _hint.AutoEllipsis = true;

        // 右侧片段列表区
        _listTitle = MakeLabel("片段列表（0）", 592, 54, 304, 22, 10f, true, Theme.Text, ContentAlignment.MiddleLeft);
        _splitBtn = MakeBtn("在这里分割", 592, 80, 94, 30, ModernButton.ButtonKind.Primary, 8.6f);
        _reverseBtn = MakeBtn("反转保留/不要", 690, 80, 114, 30, ModernButton.ButtonKind.Secondary, 8.4f);
        _resetBtn = MakeBtn("重置", 808, 80, 64, 30, ModernButton.ButtonKind.Secondary, 8.6f);
        _splitBtn.Click += (s, e) => SplitAtPlayhead();
        _reverseBtn.Click += (s, e) => ReverseKeep();
        _resetBtn.Click += (s, e) =>
        {
            if (_segs.Count == 1 && _segs[0].Keep && _segs[0].Start <= 0.05 && _segs[0].End >= _duration - 0.05) return;
            PushUndo();
            StopPlayback(true);
            _segs.Clear();
            _segs.Add(new Seg { Start = 0, End = _duration, Keep = true });
            RebuildList();
            SeekTo(0);
        };

        _list = new Panel
        {
            Location = new Point(592, 118),
            Size = new Size(304, 346),
            BackColor = Color.FromArgb(13, 18, 27),
            AutoScroll = true,
            BorderStyle = BorderStyle.FixedSingle
        };
        Controls.Add(_list);

        _undoBtn = MakeBtn("↶ 撤销", 592, 472, 148, 30, ModernButton.ButtonKind.Secondary, 8.8f);
        _redoBtn = MakeBtn("↷ 重做", 748, 472, 148, 30, ModernButton.ButtonKind.Secondary, 8.8f);
        _undoBtn.Click += (s, e) => Undo();
        _redoBtn.Click += (s, e) => Redo();

        // 底部结果与确认
        _resultLabel = MakeLabel("", 24, 576, 650, 42, 9.2f, true, Theme.Good, ContentAlignment.MiddleLeft);
        _resultLabel.AutoEllipsis = true;
        _cancelBtn = MakeBtn("取消", 700, 582, 86, 38, ModernButton.ButtonKind.Secondary, 9f);
        _okBtn = MakeBtn("完成", 794, 582, 102, 38, ModernButton.ButtonKind.Primary, 9f);
        _okBtn.Click += (s, e) => Confirm();
        _cancelBtn.Click += (s, e) => { DialogResult = DialogResult.Cancel; Close(); };
        AcceptButton = _okBtn;
        CancelButton = _cancelBtn;

        _seekTimer = new System.Windows.Forms.Timer { Interval = 140 };
        _seekTimer.Tick += async (s, e) =>
        {
            _seekTimer.Stop();
            if (!_playing && !_closing) await ShowFrameAt(_playhead);
        };
        _playTimer = new System.Windows.Forms.Timer { Interval = 125 };
        _playTimer.Tick += (s, e) =>
        {
            if (_playIndex >= _playFrames.Count)
            {
                StopPlayback(true);
                if (!_closing && !IsDisposed)
                {
                    _hint.ForeColor = Theme.SubText;
                    _hint.Text = "预览结束。拖动时间线可以继续看某一时刻的画面。";
                }
                return;
            }
            ShowImageFile(_preview, _playFrames[_playIndex]);
            _playIndex++;
        };

        FormClosing += (s, e) =>
        {
            _closing = true;
            _seekTimer.Stop();
            StopPlayback(true);
            _frameToken++;
            DisposePreviewImage();
            DisposeTimelineThumbs();
            CleanupThumbDir();
        };

        Shown += async (s, e) =>
        {
            await ShowFrameAt(0);
            _ = LoadTimelineThumbsAsync();
        };

        UpdatePosLabels();
        RebuildList();
    }

    private Label MakeLabel(string text, int x, int y, int w, int h, float size, bool bold, Color color,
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
            BackColor = BackColor,
            TextAlign = align,
            UseMnemonic = false,
            AutoEllipsis = false
        };
        Controls.Add(lb);
        return lb;
    }

    private ModernButton MakeBtn(string text, int x, int y, int w, int h, ModernButton.ButtonKind kind, float fontSize = 9f)
    {
        var b = new ModernButton
        {
            Text = text,
            Kind = kind,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Theme.F(fontSize, true)
        };
        Controls.Add(b);
        return b;
    }

    private static string Clock(double sec)
    {
        if (sec < 0) sec = 0;
        int total = (int)Math.Round(sec);
        int m = total / 60, s = total % 60;
        int h = m / 60;
        m %= 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }

    private static string FineClock(double sec)
    {
        if (sec < 0) sec = 0;
        int cs = (int)Math.Round(sec * 100);
        int m = cs / 6000;
        int s = (cs % 6000) / 100;
        int f = cs % 100;
        return $"{m:00}:{s:00}.{f:00}";
    }

    private static bool TryParseTime(string text, out double sec)
    {
        sec = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim().Replace('：', ':').Replace('。', '.');
        if (!text.Contains(':'))
            return double.TryParse(text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out sec) && sec >= 0;
        var parts = text.Split(':');
        if (parts.Length == 2)
        {
            if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double m)) return false;
            if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s)) return false;
            if (m < 0 || s < 0) return false;
            sec = m * 60 + s;
            return true;
        }
        if (parts.Length == 3)
        {
            if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double h)) return false;
            if (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double m)) return false;
            if (!double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s)) return false;
            if (h < 0 || m < 0 || s < 0) return false;
            sec = h * 3600 + m * 60 + s;
            return true;
        }
        return false;
    }

    private void JumpFromTimeBox()
    {
        if (TryParseTime(_timeBox.Text, out double t))
        {
            SeekTo(t);
        }
        else
        {
            _hint.ForeColor = Theme.Warn;
            _hint.Text = "时间写不对：可以写 12.5、00:12.5 或 1:02:12.5。";
            _timeBox.Text = FineClock(_playhead);
        }
    }

    private void UpdatePosLabels()
    {
        _posLabel.Text = Clock(_playhead) + " / " + Clock(_duration);
        if (_timeBox != null && !_timeBox.Focused) _timeBox.Text = FineClock(_playhead);
        if (_timeline != null)
        {
            _timeline.Playhead = _playhead;
            _timeline.Invalidate();
        }
    }

    private void SeekTo(double t)
    {
        if (_closing || IsDisposed) return;
        _playhead = Math.Clamp(t, 0, _duration);
        if (_playing) StopPlayback(true);
        UpdatePosLabels();
        _seekTimer.Stop();
        _seekTimer.Start();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_timeBox != null && _timeBox.Focused) return base.ProcessCmdKey(ref msg, keyData);
        if (keyData == Keys.Space)
        {
            _ = TogglePlayPreviewAsync();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Z))
        {
            Undo();
            return true;
        }
        if (keyData == (Keys.Control | Keys.Y) || keyData == (Keys.Control | Keys.Shift | Keys.Z))
        {
            Redo();
            return true;
        }
        if (keyData == Keys.C)
        {
            _ = SaveSnapshotAsync();
            return true;
        }
        if (keyData == Keys.Left) { SeekTo(_playhead - 1); return true; }
        if (keyData == Keys.Right) { SeekTo(_playhead + 1); return true; }
        if (keyData == Keys.Oemcomma) { SeekTo(_playhead - 1.0 / _fps); return true; }
        if (keyData == Keys.OemPeriod) { SeekTo(_playhead + 1.0 / _fps); return true; }
        if (keyData == Keys.I) { SplitAtPlayhead(); return true; }
        if (keyData == Keys.O) { ToggleKeepAtPlayhead(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void DisposePreviewImage()
    {
        var old = _preview.Image;
        _preview.Image = null;
        if (old != null) try { old.Dispose(); } catch { }
    }

    private void DisposeTimelineThumbs()
    {
        _timeline.Thumbs = new List<Bitmap>();
        foreach (var b in _timelineThumbs) { try { b.Dispose(); } catch { } }
        _timelineThumbs.Clear();
    }

    private void CleanupThumbDir()
    {
        if (string.IsNullOrEmpty(_thumbDir)) return;
        try { if (Directory.Exists(_thumbDir)) Directory.Delete(_thumbDir, true); } catch { }
        _thumbDir = "";
    }

    private static void ShowImageFile(PictureBox pb, string path)
    {
        try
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
        catch { }
    }

    private async Task ShowFrameAt(double t)
    {
        if (_closing || IsDisposed || string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrEmpty(_videoPath)) return;
        if (_playFrames.Count > 0 && _playing) return;
        int myToken = ++_frameToken;
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio");
        Directory.CreateDirectory(dir);
        string outPath = Path.Combine(dir, "cutframe_" + Guid.NewGuid().ToString("N") + ".jpg");
        bool ok = await Task.Run(() => FfmpegService.ExtractThumbnailAsync(_ffmpegPath, _videoPath, outPath, t));
        if (_closing || IsDisposed)
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            return;
        }
        if (!ok || myToken != _frameToken)
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            return;
        }
        Image bmp;
        try
        {
            using var fs = new FileStream(outPath, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var tmp = Image.FromStream(fs);
            bmp = new Bitmap(tmp);
            try { File.Delete(outPath); } catch { }
        }
        catch
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            return;
        }
        if (myToken != _frameToken)
        {
            bmp.Dispose();
            return;
        }
        var old = _preview.Image;
        _preview.Image = bmp;
        _preview.Invalidate();
        if (old != null) old.Dispose();
    }

    // 时间线缩略图：沿整段视频均匀抽 10 张，抽到一张显示一张
    private async Task LoadTimelineThumbsAsync()
    {
        if (_closing || IsDisposed || string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrEmpty(_videoPath)) return;
        string dir = Path.Combine(Path.GetTempPath(), "VideoStudio", "cutthumbs_" + Guid.NewGuid().ToString("N"));
        _thumbDir = dir;
        try { Directory.CreateDirectory(dir); } catch { return; }
        const int count = 10;
        for (int i = 0; i < count; i++)
        {
            if (_closing || IsDisposed) return;
            double t = (i + 0.5) / count * _duration;
            string p = Path.Combine(dir, "thumb_" + i + ".jpg");
            bool ok = await Task.Run(() => FfmpegService.ExtractThumbnailAsync(_ffmpegPath, _videoPath, p, t));
            if (_closing || IsDisposed) return;
            if (!ok) continue;
            try
            {
                using var fs = new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var tmp = Image.FromStream(fs);
                _timelineThumbs.Add(new Bitmap(tmp));
                _timeline.Thumbs = new List<Bitmap>(_timelineThumbs);
                _timeline.Invalidate();
            }
            catch { }
            try { File.Delete(p); } catch { }
        }
    }

    private async Task SaveSnapshotAsync()
    {
        if (_closing || IsDisposed || string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrEmpty(_videoPath)) return;
        string safeName = Path.GetFileNameWithoutExtension(_name);
        if (string.IsNullOrEmpty(safeName)) safeName = "画面";
        string ts = FineClock(_playhead).Replace(':', '-').Replace('.', '_');
        using var sfd = new SaveFileDialog
        {
            Title = "保存当前画面",
            Filter = "JPG 图片 (*.jpg)|*.jpg|PNG 图片 (*.png)|*.png",
            FilterIndex = 1,
            AddExtension = true,
            OverwritePrompt = true,
            FileName = safeName + "_" + ts + ".jpg",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        string path = sfd.FileName;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".jpg" && ext != ".jpeg" && ext != ".png") path += ".jpg";
        _hint.ForeColor = Theme.SubText;
        _hint.Text = "正在保存截图…";
        bool ok = await Task.Run(() => FfmpegService.ExtractSnapshotAsync(_ffmpegPath, _videoPath, path, _playhead));
        if (_closing || IsDisposed) return;
        if (ok)
        {
            _hint.ForeColor = Theme.Good;
            _hint.Text = "已保存截图：" + Path.GetFileName(path);
        }
        else
        {
            _hint.ForeColor = Theme.Warn;
            _hint.Text = "截图保存失败，换个输出文件夹再试试。";
        }
    }

    private List<Seg> Snapshot() => _segs.Select(x => new Seg { Start = x.Start, End = x.End, Keep = x.Keep }).ToList();

    private void PushUndo()
    {
        _undoStack.Push(Snapshot());
        _redoStack.Clear();
        UpdateHistoryButtons();
    }

    private void Restore(List<Seg> snap)
    {
        _segs.Clear();
        foreach (var x in snap) _segs.Add(new Seg { Start = x.Start, End = x.End, Keep = x.Keep });
    }

    private void UpdateHistoryButtons()
    {
        if (_undoBtn != null && !IsDisposed) _undoBtn.Enabled = _undoStack.Count > 0;
        if (_redoBtn != null && !IsDisposed) _redoBtn.Enabled = _redoStack.Count > 0;
    }

    private void Undo()
    {
        if (_closing || _undoStack.Count == 0) return;
        _redoStack.Push(Snapshot());
        Restore(_undoStack.Pop());
        RebuildList();
        UpdateHistoryButtons();
        _hint.ForeColor = Theme.SubText;
        _hint.Text = "已撤销上一步。";
    }

    private void Redo()
    {
        if (_closing || _redoStack.Count == 0) return;
        _undoStack.Push(Snapshot());
        Restore(_redoStack.Pop());
        RebuildList();
        UpdateHistoryButtons();
        _hint.ForeColor = Theme.SubText;
        _hint.Text = "已重做。";
    }

    private void CleanupPlaybackFiles()
    {
        foreach (var f in _playFrames)
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        }
        _playFrames.Clear();
        if (!string.IsNullOrEmpty(_playDir))
        {
            try { if (Directory.Exists(_playDir)) Directory.Delete(_playDir, true); } catch { }
            _playDir = "";
        }
    }

    private void StopPlayback(bool cleanup)
    {
        _playing = false;
        if (_playTimer != null) _playTimer.Stop();
        if (cleanup) CleanupPlaybackFiles();
        if (_playBtn != null && !IsDisposed)
        {
            _playBtn.Text = "▶ 播放剪辑预览";
            _playBtn.Enabled = true;
        }
    }

    private async Task TogglePlayPreviewAsync()
    {
        if (_playing)
        {
            StopPlayback(true);
            _hint.ForeColor = Theme.SubText;
            _hint.Text = "已停止预览。拖动时间线可以继续看某一时刻的画面。";
            await ShowFrameAt(_playhead);
            return;
        }
        var kept = _segs.Where(x => x.Keep).ToList();
        if (kept.Count == 0) return;
        if (string.IsNullOrEmpty(_ffmpegPath) || string.IsNullOrEmpty(_videoPath)) return;

        StopPlayback(true);
        _seekTimer.Stop();
        _frameToken++;
        _playing = true;
        _playBtn.Text = "抽取中…";
        _playBtn.Enabled = false;
        _hint.ForeColor = Theme.SubText;
        _hint.Text = "正在抽取保留片段的预览帧…";
        string workDir = Path.Combine(Path.GetTempPath(), "VideoStudio", "cutprev_" + Guid.NewGuid().ToString("N"));
        _playDir = workDir;
        var all = new List<string>();
        double keptDur = 0;
        try
        {
            for (int i = 0; i < kept.Count; i++)
            {
                var g = kept[i];
                double len = Math.Max(0.05, g.End - g.Start);
                keptDur += len;
                string sub = Path.Combine(workDir, "seg" + i);
                var frames = await Task.Run(() => FfmpegService.ExtractFrameSequenceAsync(
                    _ffmpegPath, _videoPath, g.Start, len, 8, 512, sub));
                all.AddRange(frames);
            }
        }
        catch { }
        if (_closing || IsDisposed)
        {
            StopPlayback(true);
            foreach (var f in all) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
            return;
        }
        if (!_playing)
        {
            foreach (var f in all) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
            try { if (Directory.Exists(workDir)) Directory.Delete(workDir, true); } catch { }
            return;
        }
        if (all.Count == 0)
        {
            StopPlayback(true);
            _hint.ForeColor = Theme.Warn;
            _hint.Text = "预览抽取失败，可以继续拖动时间线看单帧画面。";
            return;
        }
        _playFrames.Clear();
        _playFrames.AddRange(all);
        _playIndex = 0;
        _playBtn.Text = "■ 停止预览";
        _playBtn.Enabled = true;
        _hint.Text = $"预览中：保留 {kept.Count} 段 · 共 {Clock(keptDur)}（再点一下停止）";
        _playTimer.Start();
    }

    private void ToggleKeepAtPlayhead()
    {
        double t = _playhead;
        for (int i = 0; i < _segs.Count; i++)
        {
            var g = _segs[i];
            if (t >= g.Start - 0.001 && t <= g.End + 0.001)
            {
                if (g.Keep && _segs.Count(x => x.Keep) <= 1) return;
                PushUndo();
                g.Keep = !g.Keep;
                RebuildList();
                return;
            }
        }
    }

    private void ReverseKeep()
    {
        if (_segs.All(x => x.Keep))
        {
            _hint.ForeColor = Theme.Warn;
            _hint.Text = "现在整段都是保留的，全部反转就没有片段了；先分割出几段再反转。";
            return;
        }
        PushUndo();
        foreach (var g in _segs) g.Keep = !g.Keep;
        StopPlayback(true);
        RebuildList();
        _hint.ForeColor = Theme.SubText;
        _hint.Text = "已反转：原来「保留」的变成「不要」，原来「不要」的变成「保留」。";
    }

    private void SplitAtPlayhead()
    {
        double t = _playhead;
        const double margin = 0.25;
        for (int i = 0; i < _segs.Count; i++)
        {
            var g = _segs[i];
            if (t > g.Start + margin && t < g.End - margin)
            {
                PushUndo();
                var a = new Seg { Start = g.Start, End = Math.Round(t, 3), Keep = g.Keep };
                var b = new Seg { Start = Math.Round(t, 3), End = g.End, Keep = g.Keep };
                _segs[i] = a;
                _segs.Insert(i + 1, b);
                StopPlayback(true);
                RebuildList();
                _hint.ForeColor = Theme.SubText;
                _hint.Text = "已切成两段。点片段右边的「保留 / 不要」选择，↑↓ 调顺序。";
                return;
            }
        }
        _hint.ForeColor = Theme.Warn;
        _hint.Text = "这个位置切不开：把播放头拖到某一段的中间（别贴着开头或结尾）。";
    }

    private void MoveSegment(int idx, int delta)
    {
        int j = idx + delta;
        if (idx < 0 || idx >= _segs.Count || j < 0 || j >= _segs.Count) return;
        PushUndo();
        var tmp = _segs[idx];
        _segs[idx] = _segs[j];
        _segs[j] = tmp;
        StopPlayback(true);
        RebuildList();
    }

    private void RebuildList()
    {
        if (_playing) StopPlayback(true);
        _list.SuspendLayout();
        foreach (Control c in _list.Controls.Cast<Control>().ToList())
        {
            _list.Controls.Remove(c);
            c.Dispose();
        }
        int y = 4;
        for (int i = 0; i < _segs.Count; i++)
        {
            int idx = i;
            var g = _segs[i];
            var row = new Panel
            {
                Location = new Point(6, y),
                Size = new Size(276, 32),
                BackColor = g.Keep ? Color.FromArgb(22, 31, 44) : Color.FromArgb(25, 24, 31)
            };
            _list.Controls.Add(row);

            var lb = new Label
            {
                Text = $"{(i + 1)}.  {Clock(g.Start)} – {Clock(g.End)}",
                Location = new Point(8, 0),
                Size = new Size(146, 30),
                Font = Theme.F(8.6f, true),
                ForeColor = g.Keep ? Theme.Text : Theme.Muted,
                BackColor = row.BackColor,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false,
                Cursor = Cursors.Hand
            };
            lb.Click += (s, e) => SeekTo(g.Start);
            row.Controls.Add(lb);

            var keepBtn = new ModernButton
            {
                Text = g.Keep ? "保留 ✓" : "不要 ✗",
                Kind = g.Keep ? ModernButton.ButtonKind.Primary : ModernButton.ButtonKind.Secondary,
                Location = new Point(158, 3),
                Size = new Size(60, 26),
                Font = Theme.F(8f, true)
            };
            keepBtn.Click += (s, e) =>
            {
                if (_segs[idx].Keep && _segs.Count(x => x.Keep) <= 1)
                {
                    _hint.ForeColor = Theme.Warn;
                    _hint.Text = "至少得保留一段，最后一段不能改成「不要」。";
                    return;
                }
                PushUndo();
                _segs[idx].Keep = !_segs[idx].Keep;
                StopPlayback(true);
                RebuildList();
            };
            row.Controls.Add(keepBtn);

            var up = new ModernButton
            {
                Text = "↑",
                Kind = ModernButton.ButtonKind.Secondary,
                Location = new Point(222, 3),
                Size = new Size(24, 26),
                Font = Theme.F(8.4f, true),
                Enabled = i > 0
            };
            up.Click += (s, e) => MoveSegment(idx, -1);
            row.Controls.Add(up);

            var down = new ModernButton
            {
                Text = "↓",
                Kind = ModernButton.ButtonKind.Secondary,
                Location = new Point(248, 3),
                Size = new Size(24, 26),
                Font = Theme.F(8.4f, true),
                Enabled = i < _segs.Count - 1
            };
            down.Click += (s, e) => MoveSegment(idx, 1);
            row.Controls.Add(down);

            y += 36;
        }
        _list.ResumeLayout();
        _hint.ForeColor = Theme.SubText;
        _hint.Text = _baseHint;

        // 更新时间线色块（顺序号按保留片段的输出顺序显示）
        var blocks = new List<ClipTimeline.Block>();
        int order = 0;
        foreach (var g in _segs)
        {
            int ord = 0;
            if (g.Keep) ord = ++order;
            blocks.Add(new ClipTimeline.Block { Start = g.Start, End = g.End, Keep = g.Keep, Order = ord });
        }
        _timeline.Blocks = blocks;
        _timeline.Playhead = _playhead;
        _timeline.Invalidate();

        int keepCount = _segs.Count(x => x.Keep);
        double kept = _segs.Where(x => x.Keep).Sum(x => Math.Max(0, x.End - x.Start));
        _listTitle.Text = $"片段列表（{_segs.Count} 段）";
        _resultLabel.ForeColor = keepCount > 0 ? Theme.Good : Theme.Danger;
        _resultLabel.Text = keepCount > 0
            ? $"保留 {keepCount} 段，共 {Clock(kept)}（原片 {Clock(_duration)}）"
            : "一段都没保留：至少留一段再点「完成」。";
        _okBtn.Enabled = keepCount > 0;
        UpdateHistoryButtons();
    }

    private void Confirm()
    {
        var kept = _segs.Where(x => x.Keep).Select(x => new ClipSegment { Start = x.Start, End = x.End }).ToList();
        if (kept.Count == 0) return;
        if (kept.Count == 1 && kept[0].Start <= 0.05 && kept[0].End >= _duration - 0.05)
            ResultClips.Clear();
        else
            ResultClips.AddRange(kept);
        DialogResult = DialogResult.OK;
        Close();
    }
}
