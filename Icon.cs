// Glide's logo, drawn in code so it stays sharp at every size and can be shown greyed out when paused.
// A front window gliding in over a faded one behind it: moving between desktops.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

static class GlideIcon
{
    public static Bitmap Render(int size, bool enabled)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float s = size;

            // Background: rounded square with a diagonal gradient.
            var bg = new RectangleF(s * 0.02f, s * 0.02f, s * 0.96f, s * 0.96f);
            Color c1 = enabled ? Color.FromArgb(0x3D, 0x8B, 0xFF) : Color.FromArgb(0xA0, 0xA4, 0xAA);
            Color c2 = enabled ? Color.FromArgb(0x7A, 0x4D, 0xF5) : Color.FromArgb(0x6C, 0x70, 0x76);
            using (var path = Rounded(bg, s * 0.23f))
            using (var brush = new LinearGradientBrush(bg, c1, c2, 45f))
                g.FillPath(brush, path);

            // Faded window behind (the desktop you're leaving).
            var back = new RectangleF(s * 0.14f, s * 0.24f, s * 0.46f, s * 0.42f);
            using (var path = Rounded(back, s * 0.08f))
            using (var brush = new SolidBrush(Color.FromArgb(95, 255, 255, 255)))
                g.FillPath(brush, path);

            // Motion streaks between the two windows (only where there is room to see them).
            if (size >= 32)
            {
                using (var pen = new Pen(Color.FromArgb(150, 255, 255, 255), Math.Max(1f, s * 0.035f)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, s * 0.16f, s * 0.75f, s * 0.30f, s * 0.75f);
                    g.DrawLine(pen, s * 0.22f, s * 0.83f, s * 0.33f, s * 0.83f);
                }
            }

            // Solid window in front (the desktop you're gliding to).
            var front = new RectangleF(s * 0.38f, s * 0.36f, s * 0.48f, s * 0.42f);
            using (var shadow = Rounded(new RectangleF(front.X + s * 0.015f, front.Y + s * 0.03f, front.Width, front.Height), s * 0.08f))
            using (var brush = new SolidBrush(Color.FromArgb(45, 20, 10, 60)))
                g.FillPath(brush, shadow);
            using (var path = Rounded(front, s * 0.08f))
            using (var brush = new SolidBrush(Color.White))
                g.FillPath(brush, path);

            // Title bar tint on the front window.
            if (size >= 24)
            {
                var bar = new RectangleF(front.X, front.Y, front.Width, front.Height * 0.24f);
                g.SetClip(Rounded(front, s * 0.08f));
                using (var brush = new SolidBrush(Color.FromArgb(enabled ? 70 : 60, c2)))
                    g.FillRectangle(brush, bar);
                g.ResetClip();
            }
        }
        return bmp;
    }

    public static Icon CreateIcon(int size, bool enabled)
    {
        using (var bmp = Render(size, enabled))
            return Icon.FromHandle(bmp.GetHicon());
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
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
}
