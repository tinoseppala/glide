// Writes assets\glide.ico (all Windows icon sizes) and assets\glide.png (for the README)
// from the logo drawing in Icon.cs. Run tools\make-icon.cmd after changing the logo.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

static class IconGen
{
    static void Main(string[] args)
    {
        string dir = args.Length > 0 ? args[0] : "assets";
        Directory.CreateDirectory(dir);
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        var images = new List<byte[]>();
        foreach (int size in sizes)
            using (var bmp = GlideIcon.Render(size, true))
                images.Add(size == 256 ? Png(bmp) : Dib(bmp));

        using (var f = new BinaryWriter(File.Create(Path.Combine(dir, "glide.ico"))))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0);
                f.Write((short)1); f.Write((short)32);
                f.Write(images[i].Length); f.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) f.Write(img);
        }

        using (var bmp = GlideIcon.Render(512, true))
            bmp.Save(Path.Combine(dir, "glide.png"), ImageFormat.Png);
        Console.WriteLine("Wrote " + Path.Combine(dir, "glide.ico") + " and glide.png");
    }

    static byte[] Png(Bitmap bmp)
    {
        using (var ms = new MemoryStream()) { bmp.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    // Classic icon entry: BITMAPINFOHEADER + bottom-up 32-bit BGRA pixels + 1-bit AND mask.
    static byte[] Dib(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        int maskStride = ((w + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var f = new BinaryWriter(ms))
        {
            f.Write(40); f.Write(w); f.Write(h * 2); f.Write((short)1); f.Write((short)32);
            f.Write(0); f.Write(w * h * 4 + maskStride * h); f.Write(0); f.Write(0); f.Write(0); f.Write(0);
            for (int y = h - 1; y >= 0; y--)
                for (int x = 0; x < w; x++)
                {
                    Color c = bmp.GetPixel(x, y);
                    f.Write(c.B); f.Write(c.G); f.Write(c.R); f.Write(c.A);
                }
            for (int y = h - 1; y >= 0; y--)
            {
                var row = new byte[maskStride];
                for (int x = 0; x < w; x++)
                    if (bmp.GetPixel(x, y).A == 0) row[x / 8] |= (byte)(0x80 >> (x % 8));
                f.Write(row);
            }
            return ms.ToArray();
        }
    }
}
