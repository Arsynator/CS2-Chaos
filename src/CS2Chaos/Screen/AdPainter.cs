using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using CS2Chaos.Effects;

namespace CS2Chaos.Screen;

/// <summary>
/// Ad Break's picture: the video frame letterboxed into a 16:9 box with ad chrome (an "Ad" tag with the time left, a
/// progress line and a "Skip ad" box that counts down and then does nothing). Designed at <see cref="Width"/> ×
/// <see cref="Height"/> for a 1080p game (the middle of the screen) and scaled to the size asked for.
/// </summary>
public static class AdPainter
{
    public const int Width = 1216, Height = 684;

    private static readonly Color Amber = Color.FromArgb(255, 255, 196, 0);

    public static Bitmap Paint(Bitmap frame, AdView v, int width, int height)
    {
        var bmp = new Bitmap(Math.Max(1, width), Math.Max(1, height), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        Draw(g, frame, v, width, height);
        return bmp;
    }

    public static byte[] Jpeg(Bitmap frame, AdView v, int width, int height, long quality = 72)
    {
        using var bmp = new Bitmap(width, height, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bmp)) Draw(g, frame, v, width, height);
        using var ms = new MemoryStream();
        var codec = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var p = new EncoderParameters(1);
        p.Param[0] = new EncoderParameter(Encoder.Quality, quality);
        bmp.Save(ms, codec, p);
        return ms.ToArray();
    }

    private static void Draw(Graphics g, Bitmap frame, AdView v, int width, int height)
    {
        g.Clear(Color.Black);
        g.InterpolationMode = InterpolationMode.Bilinear;
        g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
        g.CompositingMode = CompositingMode.SourceCopy;
        float scale = Math.Min(width / (float)frame.Width, height / (float)frame.Height);
        float fw = frame.Width * scale, fh = frame.Height * scale;
        g.DrawImage(frame, (width - fw) / 2, (height - fh) / 2, fw, fh);
        g.CompositingMode = CompositingMode.SourceOver;

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = height / (float)Height;
        using var tagFont = new Font("Segoe UI", 20 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var font = new Font("Segoe UI", 20 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var shade = new SolidBrush(Color.FromArgb(170, 0, 0, 0));
        using var amber = new SolidBrush(Amber);

        // "Ad · 0:12" in the bottom left.
        int left = Math.Max(0, (int)Math.Ceiling(v.Duration - v.Elapsed));
        var tag = new RectangleF(18 * k, height - 62 * k, 44 * k, 32 * k);
        g.FillRectangle(amber, tag);
        g.DrawString("Ad", tagFont, Brushes.Black, tag, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        var time = v.Duration > 0 ? $"{left / 60}:{left % 60:00}" : "";
        var ts = g.MeasureString(time, font);
        if (time.Length > 0)
        {
            g.FillRectangle(shade, tag.Right + 6 * k, tag.Y, ts.Width + 14 * k, tag.Height);
            g.DrawString(time, font, Brushes.White, tag.Right + 13 * k, tag.Y + (tag.Height - ts.Height) / 2);
        }

        // "Skip ad in 3" in the bottom right; at 0 it says "Skip ad ▸" and still can't be skipped.
        var skipText = v.SkipIn > 0 ? $"Skip ad in {v.SkipIn}" : "Skip ad  ▸";
        var ss = g.MeasureString(skipText, font);
        var skip = new RectangleF(width - ss.Width - 52 * k, height - 78 * k, ss.Width + 34 * k, 48 * k);
        g.FillRectangle(shade, skip);
        using (var edge = new Pen(Color.FromArgb(200, 255, 255, 255), 1.5f * k)) g.DrawRectangle(edge, skip.X, skip.Y, skip.Width, skip.Height);
        g.DrawString(skipText, font, Brushes.White, skip.X + 17 * k, skip.Y + (skip.Height - ss.Height) / 2);

        // Progress along the bottom edge.
        float frac = v.Duration > 0 ? (float)Math.Clamp(v.Elapsed / v.Duration, 0, 1) : 0;
        using (var track = new SolidBrush(Color.FromArgb(120, 255, 255, 255))) g.FillRectangle(track, 0, height - 6 * k, width, 6 * k);
        g.FillRectangle(amber, 0, height - 6 * k, width * frac, 6 * k);
    }
}
