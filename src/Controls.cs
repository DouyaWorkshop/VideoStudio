using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace VideoStudio;

internal static class Ui
{
    public static GraphicsPath Round(RectangleF r, float radius) => Theme.Round(r, radius);
}

public sealed class RoundedPanel : Panel
{
    public int Radius { get; set; } = 14;
    public Color FillColor { get; set; } = Theme.Card;
    public Color BorderColor { get; set; } = Theme.CardBorder;

    public RoundedPanel()
    {
        BackColor = Theme.Card;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var parentColor = Parent?.BackColor ?? Theme.Bg;
        e.Graphics.Clear(parentColor);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Ui.Round(rect, Radius);
        using var fill = new SolidBrush(FillColor);
        g.FillPath(fill, path);
        if (BorderColor.A > 0)
        {
            using var pen = new Pen(BorderColor, 1f);
            g.DrawPath(pen, path);
        }
    }
}

public sealed class ToggleSwitch : Control
{
    private bool _checked;
    private float _pos;
    private readonly System.Windows.Forms.Timer _timer;

    public Color OnColor { get; set; } = Theme.Accent;
    public event EventHandler CheckedChanged;

    public ToggleSwitch()
    {
        Size = new Size(46, 24);
        Cursor = Cursors.Hand;
        TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        _timer = new System.Windows.Forms.Timer { Interval = 12 };
        _timer.Tick += (s, e) =>
        {
            float target = _checked ? 1f : 0f;
            float diff = target - _pos;
            if (Math.Abs(diff) <= 0.04f)
            {
                _pos = target;
                _timer.Stop();
            }
            else
            {
                _pos += Math.Sign(diff) * 0.16f;
            }
            Invalidate();
        };
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (_checked == value) return;
            _checked = value;
            if (IsHandleCreated) _timer.Start(); else _pos = _checked ? 1f : 0f;
            CheckedChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    protected override void OnClick(EventArgs e)
    {
        if (Enabled) Checked = !Checked;
        base.OnClick(e);
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        var track = new RectangleF(1f, 3f, Width - 2f, Height - 6f);
        Color off = Enabled ? Color.FromArgb(42, 53, 72) : Color.FromArgb(31, 39, 53);
        Color on = Enabled ? OnColor : Color.FromArgb(56, 72, 96);
        using (var path = Ui.Round(track, track.Height / 2f))
        using (var b = new SolidBrush(Theme.Blend(off, on, _pos)))
        {
            g.FillPath(b, path);
        }

        float knob = Height - 6f;
        float x = 3f + _pos * (Width - 6f - knob);
        using (var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
        {
            g.FillEllipse(shadow, x + 1f, 4f, knob, knob);
        }
        using (var kb = new SolidBrush(Enabled ? Color.White : Color.FromArgb(150, 160, 175)))
        {
            g.FillEllipse(kb, x, 3f, knob, knob);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _timer.Dispose();
        base.Dispose(disposing);
    }
}

public sealed class AccentSlider : Control
{
    private int _min = 0;
    private int _max = 100;
    private int _value = 50;
    private bool _dragging;
    private bool _hover;
    private const float Pad = 8f;

    public Color AccentColor { get; set; } = Theme.Accent;
    public event EventHandler ValueChanged;

    public AccentSlider()
    {
        Height = 28;
        TabStop = true;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
    }

    public int Minimum
    {
        get => _min;
        set { _min = value; if (_max < _min) _max = _min; Value = _value; Invalidate(); }
    }

    public int Maximum
    {
        get => _max;
        set { _max = value; if (_min > _max) _min = _max; Value = _value; Invalidate(); }
    }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, _min, _max);
            if (v == _value) return;
            _value = v;
            ValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    public void SetValueSilent(int value)
    {
        _value = Math.Clamp(value, _min, _max);
        Invalidate();
    }

    private void SetFromX(int x)
    {
        float usable = Math.Max(1f, Width - Pad * 2f);
        float ratio = Math.Clamp((x - Pad) / usable, 0f, 1f);
        Value = _min + (int)Math.Round(ratio * (_max - _min));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || !Enabled) return;
        Focus();
        _dragging = true;
        Capture = true;
        SetFromX(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging) SetFromX(e.X);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Enabled) return;
        int step = Math.Max(1, (_max - _min) / 100);
        Value += e.Delta > 0 ? step : -step;
        base.OnMouseWheel(e);
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End ||
            keyData == Keys.PageUp || keyData == Keys.PageDown)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        int step = Math.Max(1, (_max - _min) / 50);
        switch (e.KeyCode)
        {
            case Keys.Left:
            case Keys.Down:
                Value -= step; e.Handled = true; break;
            case Keys.Right:
            case Keys.Up:
                Value += step; e.Handled = true; break;
            case Keys.PageDown:
                Value -= step * 5; e.Handled = true; break;
            case Keys.PageUp:
                Value += step * 5; e.Handled = true; break;
            case Keys.Home:
                Value = _min; e.Handled = true; break;
            case Keys.End:
                Value = _max; e.Handled = true; break;
        }
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        float left = Pad;
        float right = Width - Pad;
        if (right <= left) return;
        float cy = Height / 2f;
        const float trackH = 6f;

        Color accent = Enabled ? AccentColor : Color.FromArgb(68, 82, 102);
        Color trackColor = Enabled ? Color.FromArgb(38, 49, 67) : Color.FromArgb(27, 35, 48);

        var track = new RectangleF(left, cy - trackH / 2f, right - left, trackH);
        using (var path = Ui.Round(track, trackH / 2f))
        using (var b = new SolidBrush(trackColor))
        {
            g.FillPath(b, path);
        }

        float ratio = _max > _min ? (_value - _min) / (float)(_max - _min) : 0f;
        float tx = left + ratio * (right - left);

        if (tx > left + 1f)
        {
            var filled = new RectangleF(left, cy - trackH / 2f, Math.Max(trackH, tx - left), trackH);
            using var path = Ui.Round(filled, trackH / 2f);
            using var b = new LinearGradientBrush(new PointF(left, 0), new PointF(Math.Max(left + 1f, tx), 0), accent, Theme.Blend(accent, Theme.Cyan, 0.35f));
            g.FillPath(b, path);
        }

        if ((_dragging || _hover || Focused) && Enabled)
        {
            using var halo = new SolidBrush(Color.FromArgb(42, accent));
            g.FillEllipse(halo, tx - 10f, cy - 10f, 20f, 20f);
        }
        using (var kb = new SolidBrush(Enabled ? Color.White : Color.FromArgb(140, 150, 165)))
        {
            g.FillEllipse(kb, tx - 7f, cy - 7f, 14f, 14f);
        }
        using (var pen = new Pen(accent, 2f))
        {
            g.DrawEllipse(pen, tx - 7f, cy - 7f, 14f, 14f);
        }
    }
}

public sealed class ModernButton : Button
{
    public enum ButtonKind { Primary, Secondary }

    private bool _hover;
    private bool _pressed;
    private ButtonKind _kind = ButtonKind.Secondary;

    public ButtonKind Kind
    {
        get => _kind;
        set { _kind = value; Invalidate(); }
    }

    public ModernButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Font = Theme.F(9f);
        TabStop = true;
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; _pressed = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); _pressed = false; Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Ui.Round(rect, 10f);

        Color textColor;
        if (!Enabled)
        {
            using var b = new SolidBrush(Color.FromArgb(28, 36, 49));
            g.FillPath(b, path);
            textColor = Theme.Disabled;
        }
        else if (_kind == ButtonKind.Primary)
        {
            Color baseColor = Theme.Accent;
            Color c1 = _pressed ? Theme.Blend(baseColor, Color.Black, 0.28f) : (_hover ? Theme.Blend(baseColor, Color.White, 0.18f) : baseColor);
            Color c2 = Theme.Blend(baseColor, Color.Black, 0.14f);
            using var b = new LinearGradientBrush(new PointF(0, 0), new PointF(Width, Height), c1, c2);
            g.FillPath(b, path);
            textColor = Color.White;
        }
        else
        {
            Color bg = _pressed ? Color.FromArgb(48, 60, 82) : (_hover ? Color.FromArgb(40, 51, 70) : Color.FromArgb(30, 39, 55));
            using var b = new SolidBrush(bg);
            g.FillPath(b, path);
            using var pen = new Pen(_hover ? Color.FromArgb(70, 88, 116) : Color.FromArgb(49, 62, 84), 1f);
            g.DrawPath(pen, path);
            textColor = _hover ? Theme.Text : Color.FromArgb(220, 229, 241);
        }

        TextRenderer.DrawText(g, Text, Font, new Rectangle(0, 0, Width, Height), textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}

public sealed class GradientProgress : Control
{
    private float _value;

    public float Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0f, 1f); Invalidate(); }
    }

    public GradientProgress()
    {
        Height = 10;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0, 0, Width, Height);
        using (var path = Ui.Round(rect, Height / 2f))
        using (var b = new SolidBrush(Color.FromArgb(25, 34, 49)))
        {
            g.FillPath(b, path);
        }
        float w = Width * _value;
        if (w >= 2f)
        {
            float fw = Math.Max(w, Height);
            var fr = new RectangleF(0, 0, Math.Min(fw, Width), Height);
            using var path = Ui.Round(fr, Height / 2f);
            using var b = new LinearGradientBrush(new PointF(0, 0), new PointF(Math.Max(1f, fr.Width), 0),
                Color.FromArgb(52, 124, 246), Color.FromArgb(34, 211, 238));
            g.FillPath(b, path);
        }
    }
}

public sealed class Picker : Control
{
    private readonly List<string> _items = new();
    private readonly ContextMenuStrip _menu;
    private int _selected;
    private bool _hover;
    private bool _menuOpen;

    public event EventHandler SelectedIndexChanged;

    public Picker()
    {
        Height = 30;
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = Theme.F(9f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                 ControlStyles.Selectable, true);
        _menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowCheckMargin = true,
            ShowImageMargin = false,
            DropShadowEnabled = true,
            AutoClose = true,
            Font = Theme.F(9.5f),
            Padding = new Padding(2, 4, 2, 4),
            BackColor = Color.FromArgb(21, 27, 38)
        };
        _menu.Closed += (s, e) => { _menuOpen = false; Invalidate(); };
    }

    public int Count => _items.Count;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            int v = _items.Count == 0 ? 0 : Math.Clamp(value, 0, _items.Count - 1);
            if (v == _selected) return;
            _selected = v;
            SyncChecks();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
    }

    public string SelectedItem => (_selected >= 0 && _selected < _items.Count) ? _items[_selected] : string.Empty;

    public void SetItems(IEnumerable<string> items)
    {
        _items.Clear();
        _items.AddRange(items);
        _selected = Math.Clamp(_selected, 0, Math.Max(0, _items.Count - 1));
        _menu.Items.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            var item = new ToolStripMenuItem(_items[i])
            {
                Tag = i,
                Checked = i == _selected,
                Padding = new Padding(0, 5, 10, 5),
                Font = Theme.F(9.5f)
            };
            item.Click += (s, e) =>
            {
                if (s is ToolStripMenuItem mi && mi.Tag is int idx) SelectedIndex = idx;
            };
            _menu.Items.Add(item);
        }
        Invalidate();
    }

    private void SyncChecks()
    {
        for (int i = 0; i < _menu.Items.Count; i++)
        {
            if (_menu.Items[i] is ToolStripMenuItem mi) mi.Checked = i == _selected;
        }
    }

    private void ShowMenu()
    {
        if (!Enabled || _items.Count == 0) return;
        SyncChecks();
        _menu.MinimumSize = new Size(Width, 0);
        _menuOpen = true;
        Invalidate();
        _menu.Show(this, new Point(0, Height + 2));
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        if (Enabled) ShowMenu();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left && Enabled) Focus();
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        if (!Enabled && _menu.Visible) _menu.Close();
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (!Enabled || _items.Count == 0) return;
        int next = _selected + (e.Delta > 0 ? -1 : 1);
        if (next >= 0 && next < _items.Count) SelectedIndex = next;
    }

    protected override bool IsInputKey(Keys keyData)
    {
        if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right ||
            keyData == Keys.Enter || keyData == Keys.Space)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled) return;
        if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Left)
        {
            if (_selected > 0) SelectedIndex = _selected - 1;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Right)
        {
            if (_selected < _items.Count - 1) SelectedIndex = _selected + 1;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
        {
            ShowMenu();
            e.Handled = true;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Ui.Round(rect, 8f);

        bool active = Enabled && (_hover || Focused || _menuOpen);
        Color fill = Enabled ? (active ? Theme.InputHover : Theme.Input) : Color.FromArgb(23, 30, 43);
        using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        Color border = !Enabled ? Color.FromArgb(34, 43, 58) : (active ? Theme.Accent : Theme.InputBorder);
        using (var pen = new Pen(border, active ? 1.4f : 1f)) g.DrawPath(pen, path);

        string text = _selected >= 0 && _selected < _items.Count ? _items[_selected] : string.Empty;
        Color textColor = Enabled ? Theme.Text : Theme.Disabled;
        var textRect = new Rectangle(11, 0, Width - 34, Height);
        TextRenderer.DrawText(g, text, Font, textRect, textColor,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);

        using var chevron = new Pen(Enabled ? Theme.SubText : Theme.Disabled, 1.8f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };
        float cx = Width - 15f, cy = Height / 2f - 1f;
        g.DrawLines(chevron, new[] { new PointF(cx - 4f, cy - 2f), new PointF(cx, cy + 2.5f), new PointF(cx + 4f, cy - 2f) });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _menu.Dispose();
        base.Dispose(disposing);
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var b = new SolidBrush(Color.FromArgb(21, 27, 38));
            e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var p = new Pen(Color.FromArgb(58, 72, 95));
            var r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            var g = e.Graphics;
            using var bg = new SolidBrush(Color.FromArgb(21, 27, 38));
            g.FillRectangle(bg, new Rectangle(0, 0, e.Item.Width, e.Item.Height));
            if (e.Item.Selected && e.Item.Enabled)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var r = new RectangleF(4f, 1f, e.Item.Width - 8f, e.Item.Height - 2f);
                using var path = Ui.Round(r, 6f);
                using var b = new SolidBrush(Theme.Accent);
                g.FillPath(b, path);
            }
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.Text : Theme.Disabled;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var p = new Pen(Theme.Cyan, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            int x = e.ImageRectangle.X + 2;
            int y = e.ImageRectangle.Y + 1;
            g.DrawLines(p, new[]
            {
                new Point(x + 2, y + 8),
                new Point(x + 6, y + 12),
                new Point(x + 13, y + 3)
            });
        }

        private sealed class DarkColorTable : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground => Color.FromArgb(21, 27, 38);
            public override Color MenuBorder => Color.FromArgb(58, 72, 95);
            public override Color MenuItemSelected => Theme.Accent;
            public override Color MenuItemSelectedGradientBegin => Theme.Accent;
            public override Color MenuItemSelectedGradientEnd => Theme.Accent;
            public override Color ImageMarginGradientBegin => Color.FromArgb(21, 27, 38);
            public override Color ImageMarginGradientMiddle => Color.FromArgb(21, 27, 38);
            public override Color ImageMarginGradientEnd => Color.FromArgb(21, 27, 38);
            public override Color MenuItemPressedGradientBegin => Color.FromArgb(21, 27, 38);
            public override Color MenuItemPressedGradientEnd => Color.FromArgb(21, 27, 38);
            public override Color MenuItemBorder => Color.Transparent;
            public override Color SeparatorDark => Color.FromArgb(48, 60, 80);
            public override Color SeparatorLight => Color.FromArgb(48, 60, 80);
            public override Color CheckBackground => Color.Transparent;
            public override Color CheckSelectedBackground => Color.Transparent;
            public override Color CheckPressedBackground => Color.Transparent;
        }
    }
}

public sealed class PreviewBox : Control
{
    private Image _image;
    private bool _dragOver;
    private bool _hover;

    public event EventHandler BrowseRequested;

    public PreviewBox()
    {
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    public Image Image
    {
        get => _image;
        set { _image = value; Invalidate(); }
    }

    public bool IsDragOver
    {
        get => _dragOver;
        set { if (_dragOver == value) return; _dragOver = value; Invalidate(); }
    }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        BrowseRequested?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Ui.Round(rect, 12f);

        using (var bg = new SolidBrush(Color.FromArgb(12, 17, 26)))
        {
            g.FillPath(bg, path);
        }

        if (_image != null)
        {
            var state = g.Save();
            g.SetClip(path);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float scale = Math.Min((Width - 2f) / _image.Width, (Height - 2f) / _image.Height);
            float dw = _image.Width * scale, dh = _image.Height * scale;
            var dest = new RectangleF((Width - dw) / 2f, (Height - dh) / 2f, dw, dh);
            g.DrawImage(_image, dest);
            g.Restore(state);
            using var border = new Pen(Color.FromArgb(45, 59, 82), 1f);
            g.DrawPath(border, path);
        }
        else
        {
            using var border = new Pen(_hover ? Color.FromArgb(70, 128, 232) : Color.FromArgb(52, 68, 92), 1.3f)
            {
                DashStyle = DashStyle.Dash,
                DashPattern = new[] { 5f, 4f }
            };
            g.DrawPath(border, path);

            float cx = Width / 2f;
            float cy = Height / 2f;
            var iconRect = new RectangleF(cx - 24f, cy - 40f, 48f, 34f);
            using (var pen = new Pen(Theme.SubText, 1.6f))
            {
                using var ip = Ui.Round(iconRect, 7f);
                g.DrawPath(pen, ip);
            }
            using (var tri = new SolidBrush(Theme.SubText))
            {
                g.FillPolygon(tri, new[]
                {
                    new PointF(cx - 6f, cy - 34f),
                    new PointF(cx - 6f, cy - 14f),
                    new PointF(cx + 11f, cy - 24f)
                });
            }
            using var f1 = Theme.F(9f, true);
            TextRenderer.DrawText(g, "点击选择视频，或拖到这里", f1,
                new Rectangle(4, (int)cy + 2, Width - 8, 24), Theme.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            using var f2 = Theme.F(7.8f);
            TextRenderer.DrawText(g, "MP4 / MOV / MKV / AVI / WEBM", f2,
                new Rectangle(4, (int)cy + 26, Width - 8, 18), Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }

        if (_dragOver)
        {
            using var overlay = new SolidBrush(Color.FromArgb(110, 30, 64, 150));
            g.FillPath(overlay, path);
            using var pen = new Pen(Theme.Cyan, 2f);
            g.DrawPath(pen, path);
            using var f3 = Theme.F(9.5f, true);
            TextRenderer.DrawText(g, "松开以载入视频", f3,
                new Rectangle(0, 0, Width, Height), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}

public sealed class IconBadge : Control
{
    public enum BadgeKind { Blur, Upscale, Fps }

    public BadgeKind Kind { get; set; } = BadgeKind.Blur;

    public IconBadge()
    {
        Size = new Size(34, 34);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        g.SmoothingMode = SmoothingMode.AntiAlias;

        Color c1, c2;
        switch (Kind)
        {
            case BadgeKind.Upscale:
                c1 = Color.FromArgb(124, 92, 246);
                c2 = Color.FromArgb(192, 108, 255);
                break;
            case BadgeKind.Fps:
                c1 = Color.FromArgb(14, 165, 233);
                c2 = Color.FromArgb(34, 211, 238);
                break;
            default:
                c1 = Color.FromArgb(37, 110, 244);
                c2 = Color.FromArgb(56, 189, 248);
                break;
        }

        var rect = new RectangleF(0, 0, Width, Height);
        using var path = Ui.Round(rect, 10f);
        using var b = new LinearGradientBrush(new PointF(0, 0), new PointF(Width, Height), c1, c2);
        g.FillPath(b, path);

        if (Kind == BadgeKind.Blur)
        {
            using var pen = new Pen(Color.White, 2.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, 9, 11.5f, 21, 11.5f);
            g.DrawLine(pen, 7, 17f, 25, 17f);
            g.DrawLine(pen, 10, 22.5f, 19, 22.5f);
            using var dot = new SolidBrush(Color.FromArgb(210, 255, 255, 255));
            g.FillEllipse(dot, 22.5f, 20.5f, 4.5f, 4.5f);
        }
        else
        {
            string text = Kind == BadgeKind.Upscale ? "4K" : "120";
            using var font = Theme.F(Kind == BadgeKind.Upscale ? 10f : 8.4f, true);
            TextRenderer.DrawText(g, text, font, new Rectangle(0, 0, Width, Height - 1), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        }
    }
}

public sealed class HeaderBadge : Control
{
    public HeaderBadge()
    {
        Font = Theme.F(8.2f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var rect = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
        using var path = Ui.Round(rect, Height / 2f);
        using (var b = new SolidBrush(Color.FromArgb(17, 28, 42))) g.FillPath(b, path);
        using (var p = new Pen(Color.FromArgb(35, 59, 78), 1f)) g.DrawPath(p, path);
        using (var dot = new SolidBrush(Theme.Good)) g.FillEllipse(dot, 12f, Height / 2f - 3.5f, 7f, 7f);
        TextRenderer.DrawText(g, Text, Font, new Rectangle(25, 0, Width - 30, Height), Color.FromArgb(176, 203, 196),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
    }
}