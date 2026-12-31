using System.Drawing.Drawing2D;

namespace VideoStudio;

internal static class Theme
{
    public static readonly Color Bg = Color.FromArgb(11, 15, 22);
    public static readonly Color Card = Color.FromArgb(20, 26, 36);
    public static readonly Color CardBorder = Color.FromArgb(36, 46, 63);
    public static readonly Color Line = Color.FromArgb(34, 44, 60);
    public static readonly Color Input = Color.FromArgb(27, 36, 51);
    public static readonly Color InputHover = Color.FromArgb(33, 44, 62);
    public static readonly Color InputBorder = Color.FromArgb(45, 57, 76);
    public static readonly Color Text = Color.FromArgb(238, 243, 251);
    public static readonly Color SubText = Color.FromArgb(151, 166, 186);
    public static readonly Color Muted = Color.FromArgb(100, 116, 139);
    public static readonly Color Disabled = Color.FromArgb(78, 90, 108);
    public static Color Accent = Color.FromArgb(59, 130, 246);

    public static readonly Color[] AccentChoices =
    {
        Color.FromArgb(59, 130, 246),  // 蓝
        Color.FromArgb(34, 211, 238),  // 青
        Color.FromArgb(52, 211, 153),  // 绿
        Color.FromArgb(139, 92, 246),   // 紫
        Color.FromArgb(245, 158, 11),  // 橙
        Color.FromArgb(236, 72, 153)    // 粉
    };
    public static readonly string[] AccentNames = { "蓝", "青", "绿", "紫", "橙", "粉" };
    public static readonly Color Cyan = Color.FromArgb(34, 211, 238);
    public static readonly Color Violet = Color.FromArgb(139, 92, 246);
    public static readonly Color Good = Color.FromArgb(52, 211, 153);
    public static readonly Color Warn = Color.FromArgb(251, 191, 36);
    public static readonly Color Danger = Color.FromArgb(248, 113, 113);

    public static Font F(float size, bool bold = false)
    {
        return new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
    }

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0)
        {
            path.Dispose();
            return new GraphicsPath();
        }
        float rad = Math.Min(radius, Math.Min(r.Width, r.Height) / 2f);
        if (rad <= 0.1f)
        {
            path.AddRectangle(r);
            return path;
        }
        float d = rad * 2f;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static string FormatTime(double seconds)
    {
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        int total = (int)Math.Round(seconds);
        int h = total / 3600, m = (total % 3600) / 60, s = total % 60;
        return h > 0 ? $"{h:00}:{m:00}:{s:00}" : $"{m:00}:{s:00}";
    }
}