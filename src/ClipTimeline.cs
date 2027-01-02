using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace VideoStudio;

/// <summary>剪辑时间线控件：带缩略图、刻度、保留/不要色块，点击或拖动可以移动播放头。</summary>
public sealed class ClipTimeline : Control
{
    public sealed class Block
    {
        public double Start, End;
        public bool Keep;
        public int Order;
    }

    public double Duration { get; set; } = 1;
    public double Playhead { get; set; }
    public List<Block> Blocks { get; set; } = new();
    public List<Bitmap> Thumbs { get; set; } = new();

    public event Action<double> SeekRequested;

    private bool _dragging;

    public ClipTimeline()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = false;
        Height = 92;
    }

    private float XOf(double t)
    {
        double d = Math.Max(0.05, Duration);
        return (float)(Math.Clamp(t / d, 0, 1) * Math.Max(1, Width - 1));
    }

    private double TOf(float x)
    {
        double d = Math.Max(0.05, Duration);
        return Math.Clamp(x / Math.Max(1, Width - 1) * d, 0, d);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;

        int w = Width, h = Height;
        using (var bg = new SolidBrush(Color.FromArgb(11, 16, 25)))
            g.FillRectangle(bg, 0, 0, w, h);

        const int rulerH = 20;
        int contentTop = rulerH;
        int contentH = h - rulerH;

        // 缩略图条
        if (Thumbs != null && Thumbs.Count > 0 && contentH > 4)
        {
            float tileW = w / (float)Thumbs.Count;
            for (int i = 0; i < Thumbs.Count; i++)
            {
                var bmp = Thumbs[i];
                if (bmp == null) continue;
                var dest = new RectangleF(i * tileW, contentTop, tileW + 0.5f, contentH);
                // 按 16:9 居中裁切，避免缩略图被拉扁
                float destAspect = dest.Width / Math.Max(1f, dest.Height);
                float srcAspect = bmp.Width / (float)Math.Max(1, bmp.Height);
                RectangleF src;
                if (srcAspect > destAspect)
                {
                    float cw = bmp.Height * destAspect;
                    src = new RectangleF((bmp.Width - cw) / 2f, 0, cw, bmp.Height);
                }
                else
                {
                    float ch = bmp.Width / destAspect;
                    src = new RectangleF(0, (bmp.Height - ch) / 2f, bmp.Width, ch);
                }
                g.DrawImage(bmp, dest, src, GraphicsUnit.Pixel);
            }
        }
        else if (contentH > 4)
        {
            using var lg = new LinearGradientBrush(new Rectangle(0, contentTop, Math.Max(1, w), contentH),
                Color.FromArgb(24, 33, 48), Color.FromArgb(15, 22, 34), LinearGradientMode.Horizontal);
            g.FillRectangle(lg, 0, contentTop, w, contentH);
        }

        // 保留/不要片段色块
        var accent = Theme.Accent;
        if (Blocks != null)
        {
            foreach (var b in Blocks)
            {
                float x1 = XOf(b.Start);
                float x2 = XOf(b.End);
                float bw = Math.Max(1.5f, x2 - x1);
                var rect = new RectangleF(x1, contentTop, bw, contentH);
                if (b.Keep)
                {
                    using var fill = new SolidBrush(Color.FromArgb(58, accent));
                    g.FillRectangle(fill, rect);
                    using var pen = new Pen(Color.FromArgb(235, accent), 2f);
                    g.DrawRectangle(pen, x1 + 1, contentTop + 1, Math.Max(1, bw - 2), contentH - 2);
                    // 顺序号小圆角标
                    if (b.Order > 0 && bw >= 18)
                    {
                        string txt = b.Order.ToString();
                        using var badgeFont = Theme.F(7.5f, true);
                        var sz = g.MeasureString(txt, badgeFont);
                        float bwid = Math.Max(16, sz.Width + 6);
                        var badge = new RectangleF(x1 + 4, contentTop + 4, bwid, 16);
                        using var path = RoundRect(badge, 5);
                        using var badgeFill = new SolidBrush(Color.FromArgb(230, accent));
                        g.FillPath(badgeFill, path);
                        using var tb = new SolidBrush(Color.FromArgb(8, 12, 18));
                        g.DrawString(txt, badgeFont, tb, badge.X + (badge.Width - sz.Width) / 2, badge.Y + 1);
                    }
                }
                else
                {
                    using var fill = new SolidBrush(Color.FromArgb(165, 8, 12, 18));
                    g.FillRectangle(fill, rect);
                    using var hatchPen = new Pen(Color.FromArgb(95, Theme.Danger), 1.2f);
                    g.SetClip(new RectangleF(x1, contentTop, bw, contentH));
                    for (float d = -contentH; d < bw + contentH; d += 9)
                        g.DrawLine(hatchPen, x1 + d, contentTop + contentH, x1 + d + contentH, contentTop);
                    g.ResetClip();
                    using var pen = new Pen(Color.FromArgb(150, Theme.Danger), 1.5f);
                    g.DrawRectangle(pen, x1 + 0.5f, contentTop + 0.5f, Math.Max(1, bw - 1), contentH - 1);
                    if (bw >= 30)
                    {
                        using var f = Theme.F(7.2f, true);
                        using var tb = new SolidBrush(Color.FromArgb(210, Theme.Danger));
                        g.DrawString("不要", f, tb, x1 + (bw - g.MeasureString("不要", f).Width) / 2, contentTop + (contentH - 14) / 2f);
                    }
                }
            }
        }

        // 时间刻度
        using (var rulerBg = new SolidBrush(Color.FromArgb(15, 21, 32)))
            g.FillRectangle(rulerBg, 0, 0, w, rulerH);
        using (var linePen = new Pen(Color.FromArgb(46, 60, 82), 1f))
            g.DrawLine(linePen, 0, rulerH - 0.5f, w, rulerH - 0.5f);

        double dur = Math.Max(0.05, Duration);
        double step = ChooseStep(dur, w);
        using (var tickPen = new Pen(Color.FromArgb(70, 88, 112), 1f))
        using (var tickFont = Theme.F(7.2f))
        using (var tickBrush = new SolidBrush(Theme.SubText))
        {
            for (double t = 0; t <= dur + 0.0001; t += step)
            {
                float x = XOf(t);
                g.DrawLine(tickPen, x, rulerH - 6, x, rulerH);
                string lbl = TickLabel(t);
                var sz = g.MeasureString(lbl, tickFont);
                float lx = Math.Clamp(x + 3, 0, Math.Max(0, w - sz.Width - 2));
                g.DrawString(lbl, tickFont, tickBrush, lx, 2);
            }
        }

        // 播放头
        float px = XOf(Playhead);
        using (var glow = new Pen(Color.FromArgb(70, 255, 255, 255), 5f))
            g.DrawLine(glow, px, rulerH, px, h);
        using (var ph = new Pen(Color.White, 2f))
            g.DrawLine(ph, px, rulerH - 2, px, h);
        using (var tri = new SolidBrush(Color.White))
        {
            var pts = new[] { new PointF(px - 5, rulerH - 8), new PointF(px + 5, rulerH - 8), new PointF(px, rulerH) };
            g.FillPolygon(tri, pts);
        }

        // 边框
        using var border = new Pen(Theme.Line, 1f);
        g.DrawRectangle(border, 0.5f, 0.5f, w - 1, h - 1);
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static double ChooseStep(double duration, int width)
    {
        double[] steps = { 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1200, 1800, 3600 };
        double minPx = 62;
        foreach (double s in steps)
        {
            if (s / duration * Math.Max(1, width) >= minPx) return s;
        }
        return steps[^1];
    }

    private static string TickLabel(double t)
    {
        int total = (int)Math.Round(t);
        int h = total / 3600, m = (total % 3600) / 60, s = total % 60;
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _dragging = true;
        Capture = true;
        Focus();
        SeekRequested?.Invoke(TOf(e.X));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_dragging) return;
        SeekRequested?.Invoke(TOf(e.X));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging) return;
        _dragging = false;
        Capture = false;
        SeekRequested?.Invoke(TOf(e.X));
    }
}
