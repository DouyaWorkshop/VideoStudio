using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace VideoStudio;

/// <summary>「音频格式转换」小窗口：选音频/视频文件 → 选格式 → 转成 MP3 / WAV / FLAC / M4A / OGG。</summary>
public sealed class AudioConvertForm : Form
{
    private readonly string _ffmpeg;
    private readonly TextBox _inputBox, _outDirBox;
    private readonly Picker _formatPicker, _qualityPicker;
    private readonly Label _note, _status;
    private readonly GradientProgress _progress;
    private readonly ModernButton _runBtn, _closeBtn, _openBtn, _pickBtn, _dirBtn;

    private CancellationTokenSource _cts;
    private string _lastOut = "";
    private bool _busy;

    public AudioConvertForm(string ffmpeg, string defaultInput, string defaultOutDir)
    {
        _ffmpeg = ffmpeg;
        Text = "音频格式转换";
        ClientSize = new Size(610, 392);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Card;
        ForeColor = Theme.Text;
        Font = Theme.F(9f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AllowDrop = true;

        var lblIn = Lbl("要转换的文件", 24, 18, 200, 22, 9.6f, true, Theme.Text);
        _inputBox = MakeBox(24, 44, 466);
        _inputBox.PlaceholderText = "音频或视频文件都可以（视频会只取声音）";
        _inputBox.AllowDrop = true;
        _inputBox.DragEnter += (s, e) =>
        {
            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
        };
        _inputBox.DragDrop += (s, e) =>
        {
            if (e.Data != null && e.Data.GetData(DataFormats.FileDrop) is string[] fs && fs.Length > 0)
                SetInput(fs[0]);
        };
        _pickBtn = MakeBtn("选择文件", 500, 42, 86, 32, ModernButton.ButtonKind.Secondary);
        _pickBtn.Click += (s, e) =>
        {
            using var of = new OpenFileDialog
            {
                Title = "选择要转换的音频或视频",
                Filter = "音频/视频|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.mp4;*.mov;*.mkv;*.avi;*.webm;*.flv;*.ts;*.m4s|所有文件|*.*"
            };
            if (of.ShowDialog(this) == DialogResult.OK) SetInput(of.FileName);
        };

        Lbl("支持常见音频（MP3 / WAV / FLAC / M4A / AAC / OGG / WMA…），也能把视频里的声音转出来。", 24, 76, 562, 20, 8.2f, false, Theme.SubText);

        Lbl("转成什么格式", 24, 108, 160, 22, 9.6f, true, Theme.Text);
        _formatPicker = new Picker { Location = new Point(24, 134), Size = new Size(260, 30) };
        _formatPicker.SetItems(AudioConverter.Labels);
        _formatPicker.SelectedIndex = 0;
        Controls.Add(_formatPicker);

        Lbl("音质", 298, 108, 160, 22, 9.6f, true, Theme.Text);
        _qualityPicker = new Picker { Location = new Point(298, 134), Size = new Size(278, 30) };
        _qualityPicker.SetItems(AudioConverter.QualityLabels);
        _qualityPicker.SelectedIndex = 1;
        Controls.Add(_qualityPicker);

        _note = Lbl("", 24, 172, 562, 20, 8.2f, false, Theme.SubText);
        _note.AutoEllipsis = true;

        Lbl("保存到", 24, 204, 160, 22, 9.6f, true, Theme.Text);
        _outDirBox = MakeBox(24, 230, 466);
        _outDirBox.PlaceholderText = "转换后的文件存到哪个文件夹";
        _dirBtn = MakeBtn("浏览…", 500, 228, 86, 32, ModernButton.ButtonKind.Secondary);
        _dirBtn.Click += (s, e) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "选择转换后的保存文件夹" };
            if (Directory.Exists(_outDirBox.Text)) fbd.SelectedPath = _outDirBox.Text;
            if (fbd.ShowDialog(this) == DialogResult.OK) _outDirBox.Text = fbd.SelectedPath;
        };

        _status = Lbl("选好文件后点「开始转换」", 24, 274, 562, 22, 9.2f, false, Theme.SubText, ContentAlignment.MiddleLeft);
        _status.AutoEllipsis = true;
        _progress = new GradientProgress { Location = new Point(24, 302), Size = new Size(562, 10) };
        Controls.Add(_progress);

        _openBtn = MakeBtn("打开文件夹", 24, 334, 116, 38, ModernButton.ButtonKind.Secondary);
        _openBtn.Visible = false;
        _openBtn.Click += (s, e) => OpenOutput();

        _runBtn = MakeBtn("开始转换", 374, 334, 110, 38, ModernButton.ButtonKind.Primary);
        _runBtn.Font = Theme.F(10f, true);
        _runBtn.Click += async (s, e) => await StartConvertAsync();

        _closeBtn = MakeBtn("关闭", 496, 334, 90, 38, ModernButton.ButtonKind.Secondary);
        _closeBtn.Click += (s, e) =>
        {
            if (_busy) { try { _cts?.Cancel(); } catch { } return; }
            Close();
        };

        _formatPicker.SelectedIndexChanged += (s, e) => RefreshFormatUi();
        RefreshFormatUi();

        if (!string.IsNullOrWhiteSpace(defaultInput) && File.Exists(defaultInput)) SetInput(defaultInput);
        else if (!string.IsNullOrWhiteSpace(defaultOutDir)) _outDirBox.Text = defaultOutDir;

        FormClosing += (s, e) =>
        {
            if (_busy)
            {
                e.Cancel = true;
                try { _cts?.Cancel(); } catch { }
            }
        };
        lblIn.UseMnemonic = false;
    }

    private Label Lbl(string text, int x, int y, int w, int h, float size, bool bold, Color color,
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

    private TextBox MakeBox(int x, int y, int w)
    {
        var tb = new TextBox
        {
            Location = new Point(x, y),
            Size = new Size(w, 28),
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = Color.FromArgb(13, 18, 27),
            ForeColor = Theme.Text,
            Font = Theme.F(9.2f)
        };
        Controls.Add(tb);
        return tb;
    }

    private ModernButton MakeBtn(string text, int x, int y, int w, int h, ModernButton.ButtonKind kind)
    {
        var b = new ModernButton
        {
            Text = text,
            Kind = kind,
            Location = new Point(x, y),
            Size = new Size(w, h),
            Font = Theme.F(9f, true)
        };
        Controls.Add(b);
        return b;
    }

    private void SetInput(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _inputBox.Text = path;
        string dir = Path.GetDirectoryName(path) ?? "";
        if (string.IsNullOrWhiteSpace(_outDirBox.Text) || !Directory.Exists(_outDirBox.Text))
            _outDirBox.Text = dir;
        _openBtn.Visible = false;
        _status.ForeColor = Theme.SubText;
        _status.Text = "选好格式后点「开始转换」";
    }

    private void RefreshFormatUi()
    {
        bool lossless = AudioConverter.IsLossless(_formatPicker.SelectedIndex);
        _qualityPicker.Enabled = !lossless;
        _note.ForeColor = Theme.SubText;
        if (lossless)
            _note.Text = "WAV / FLAC 是无损格式，不用选音质，转完音质不会变差（WAV 文件最大）。";
        else
            _note.Text = _formatPicker.SelectedIndex switch
            {
                3 => "M4A 适合苹果手机、平板；「标准」一般就够，想更清楚选「高音质」。",
                4 => "OGG 适合游戏、网页；「标准」一般就够。",
                _ => "MP3 哪都能播；「标准」一般够用，「高音质」320k 更清楚、文件更大。"
            };
    }

    private bool IsSupportedExt(string ext)
    {
        ext = (ext ?? "").TrimStart('.').ToLowerInvariant();
        return AudioConverter.Exts.Contains(ext) || new[]
        {
            "aac", "opus", "wma", "mp4", "mov", "mkv", "avi", "webm", "flv", "ts", "m4s", "m2ts", "3gp", "aiff", "aif", "amr", "ape"
        }.Contains(ext);
    }

    private string BuildOutputPath(string input, string outDir, int fmtIdx)
    {
        string ext = AudioConverter.Extension(fmtIdx);
        string stem = Path.GetFileNameWithoutExtension(input);
        string cand = Path.Combine(outDir, stem + "." + ext);
        string fullIn = Path.GetFullPath(input);
        if (string.Equals(Path.GetFullPath(cand), fullIn, StringComparison.OrdinalIgnoreCase) || File.Exists(cand))
        {
            stem += "_转换后";
            cand = Path.Combine(outDir, stem + "." + ext);
            int n = 2;
            while (File.Exists(cand))
            {
                cand = Path.Combine(outDir, stem + "_" + n + "." + ext);
                n++;
            }
        }
        return cand;
    }

    private async Task StartConvertAsync()
    {
        if (_busy) return;
        string input = _inputBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(input) || !File.Exists(input))
        {
            MessageBox.Show(this, "先选一个要转换的音频或视频文件。", "音频格式转换", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (!IsSupportedExt(Path.GetExtension(input)))
        {
            var r = MessageBox.Show(this, "这个文件类型没怎么见过，可能转不出来。\n还是想试试吗？", "音频格式转换",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (r != DialogResult.Yes) return;
        }
        string outDir = _outDirBox.Text.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(outDir))
        {
            MessageBox.Show(this, "请选择转换后的保存文件夹。", "音频格式转换", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        try { Directory.CreateDirectory(outDir); }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存文件夹打不开／建不了：\n" + ex.Message, "音频格式转换", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        int fmtIdx = _formatPicker.SelectedIndex;
        int qualIdx = _qualityPicker.SelectedIndex;
        string outPath = BuildOutputPath(input, outDir, fmtIdx);

        _busy = true;
        _cts = new CancellationTokenSource();
        _runBtn.Enabled = false;
        _pickBtn.Enabled = false;
        _dirBtn.Enabled = false;
        _inputBox.Enabled = false;
        _outDirBox.Enabled = false;
        _formatPicker.Enabled = false;
        _qualityPicker.Enabled = false;
        _closeBtn.Text = "取消转换";
        _openBtn.Visible = false;
        _progress.Value = 0;
        _status.ForeColor = Theme.SubText;
        _status.Text = "正在转换，请稍候…";

        try
        {
            var done = await AudioConverter.ConvertAsync(_ffmpeg, input, outPath, fmtIdx, qualIdx,
                s => { },
                p => { _progress.Value = (float)p; },
                _cts.Token);
            _lastOut = done;
            long len = new FileInfo(done).Length;
            string sz = len >= 1024 * 1024 ? (len / 1024.0 / 1024.0).ToString("0.0") + " MB" : (len / 1024.0).ToString("0") + " KB";
            _progress.Value = 1;
            _status.ForeColor = Theme.Good;
            _status.Text = $"转换完成：{Path.GetFileName(done)}（{sz}）";
            _openBtn.Visible = true;
        }
        catch (OperationCanceledException)
        {
            _progress.Value = 0;
            _status.ForeColor = Theme.Warn;
            _status.Text = "已取消，没有生成文件。";
        }
        catch (Exception ex)
        {
            _progress.Value = 0;
            _status.ForeColor = Theme.Danger;
            _status.Text = "转换失败";
            MessageBox.Show(this, ex.Message, "音频格式转换", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _busy = false;
            try { _cts?.Dispose(); } catch { }
            _cts = null;
            _runBtn.Enabled = true;
            _pickBtn.Enabled = true;
            _dirBtn.Enabled = true;
            _inputBox.Enabled = true;
            _outDirBox.Enabled = true;
            _formatPicker.Enabled = true;
            RefreshFormatUi();
            _closeBtn.Text = "关闭";
        }
    }

    private void OpenOutput()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_lastOut) && File.Exists(_lastOut))
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + _lastOut + "\"") { UseShellExecute = true });
            else
            {
                string dir = _outDirBox.Text.Trim();
                if (Directory.Exists(dir))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
        }
        catch { }
    }
}
