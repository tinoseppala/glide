// Glide's logo, drawn in code so it stays sharp at every size.
// A line-style screen with a window gliding into it, speed lines behind the window, and a faded
// second screen behind it for the workspace you're leaving.
//   Render(...)      app icon: white symbol on a coloured tile (exe, README)
//   RenderTray(...)  symbol only, white (or dark for a light taskbar), dimmed when paused

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Microsoft.Win32;

static class GlideIcon
{
    /// App icon: white symbol on a rounded gradient tile.
    public static Bitmap Render(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Setup(g);
            float s = size;
            var tile = new RectangleF(s * 0.02f, s * 0.02f, s * 0.96f, s * 0.96f);
            Color c1 = enabled ? Color.FromArgb(0x4C, 0x7D, 0xFF) : Color.FromArgb(0x9A, 0x9E, 0xA5);
            Color c2 = enabled ? Color.FromArgb(0x6A, 0x3C, 0xE8) : Color.FromArgb(0x5F, 0x63, 0x6A);
            using (var path = Rounded(tile, s * 0.23f))
            using (var brush = new LinearGradientBrush(tile, c1, c2, 50f))
                g.FillPath(brush, path);
            // Soft highlight across the top for depth.
            using (var path = Rounded(tile, s * 0.23f))
            using (var brush = new LinearGradientBrush(tile, Color.FromArgb(40, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                g.FillPath(brush, path);

            DrawSymbol(g, s * 0.16f, s * 0.15f, s * 0.68f, Color.White, size);
        }
        return bmp;
    }

    /// Tray icon: just the symbol, coloured for the taskbar theme.
    public static Bitmap RenderTray(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            Setup(g);
            Color c = TaskbarIsLight() ? Color.FromArgb(0x1C, 0x1C, 0x1C) : Color.White;
            if (!enabled) c = Color.FromArgb(110, c);
            DrawSymbol(g, 0, 0, size, c, size);
        }
        return bmp;
    }

    public static Icon CreateTrayIcon(int size, bool enabled)
    {
        using (var bmp = RenderTray(size, enabled))
            return Icon.FromHandle(bmp.GetHicon());
    }

    static void DrawSymbol(Graphics g, float x0, float y0, float s, Color col, int pixelSize)
    {
        bool tiny = pixelSize * (s / pixelSize) < 22; // symbol drawn smaller than ~22 px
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

    static RectangleF Inflate(RectangleF r, float d)
    {
        return new RectangleF(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);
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
