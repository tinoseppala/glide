// Glide's logo, drawn in code so it stays sharp at every size.
// A line-style screen (the workspace) gliding to the right, with speed lines trailing behind it.
// Used for the tray icon: white (or dark on a light taskbar), dimmed when paused.
// assets\glide.ico and assets\glide.png were rendered from the same drawing.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

static class GlideIcon
{
    /// Tray icon: just the symbol, coloured for the taskbar theme.
    public static Bitmap RenderTray(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Setup(g);
            Color c = TaskbarIsLight() ? Color.FromArgb(0x1C, 0x1C, 0x1C) : Color.White;
            if (!enabled) c = Color.FromArgb(110, c);
            DrawSymbol(g, 0, 0, size, c);
        }
        return bmp;
    }

    public static Icon CreateTrayIcon(int size, bool enabled)
    {
        using (var bmp = RenderTray(size, enabled))
            return Icon.FromHandle(bmp.GetHicon());
    }

    static void DrawSymbol(Graphics g, float x0, float y0, float s, Color col)
    {
        bool tiny = s < 22; // at tray sizes: thicker lines, fewer details
        float stroke = Math.Max(tiny ? 1.6f : 1.2f, s * (tiny ? 0.10f : 0.075f));

        Func<float, float, float, float, RectangleF> R = (x, y, w, h) => new RectangleF(x0 + x * s, y0 + y * s, w * s, h * s);

        // The workspace: a screen gliding to the right, with speed lines trailing behind it.
        var screen = R(0.30f, 0.16f, 0.66f, 0.52f);
        using (var pen = new Pen(col, stroke) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
        {
            using (var path = Rounded(screen, s * 0.09f))
                g.DrawPath(pen, path);

            // Stand.
            float cx = screen.X + screen.Width / 2;
            g.DrawLine(pen, cx, screen.Bottom + stroke / 2, cx, y0 + 0.80f * s);
            g.DrawLine(pen, cx - 0.13f * s, y0 + 0.84f * s, cx + 0.13f * s, y0 + 0.84f * s);

            // A window on the screen.
            var win = R(0.46f, 0.30f, 0.34f, 0.24f);
            using (var path = Rounded(win, s * 0.045f))
            using (var brush = new SolidBrush(col))
                g.FillPath(brush, path);

            // Speed lines, longest in the middle, fading out to the left.
            float gap = 0.06f * s, right = screen.X - gap;
            float[] ys = tiny ? new[] { 0.30f, 0.54f } : new[] { 0.27f, 0.42f, 0.57f };
            float[] lens = tiny ? new[] { 0.14f, 0.20f } : new[] { 0.12f, 0.22f, 0.15f };
            for (int i = 0; i < ys.Length; i++)
            {
                float y = y0 + ys[i] * s, left = right - lens[i] * s;
                using (var brush = new LinearGradientBrush(new PointF(left - stroke * 2, y), new PointF(right + stroke, y), Color.FromArgb(0, col), col))
                using (var line = new Pen(brush, stroke * (tiny ? 1f : 0.85f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawLine(line, left, y, right, y);
            }
        }
    }

    public static bool TaskbarIsLight()
    {
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                return k != null && Convert.ToInt32(k.GetValue("SystemUsesLightTheme", 0)) == 1;
        }
        catch { return false; }
    }

    static void Setup(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);
    }


    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
