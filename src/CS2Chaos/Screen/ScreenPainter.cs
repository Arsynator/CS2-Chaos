using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using CS2Chaos.Effects;

namespace CS2Chaos.Screen;

/// <summary>
/// Draws one screen layer as a transparent picture of the given size. Everything comes from (kind, seed, step), so the
/// window over the game and the OBS overlay show the same thing. The fade is not drawn here (<see cref="ScreenLook"/>).
/// </summary>
public static class ScreenPainter
{
    public static Bitmap Paint(ScreenKind kind, int seed, int step, int width, int height)
    {
        width = Math.Clamp(width, 16, 7680);
        height = Math.Clamp(height, 16, 4320);
        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.CompositingQuality = CompositingQuality.HighQuality;
        switch (kind)
        {
            case ScreenKind.Tunnel:
                Radial(g, width, height, Color.Black, (dc, _) => Smooth(0.5, 0.78, dc));
                break;
            case ScreenKind.Blinding:
                Radial(g, width, height, Color.White, (_, de) => 1 - 0.3 * Smooth(0.3, 1.4, de));
                break;
            case ScreenKind.Sleepy:
                g.Clear(Color.Black);
                break;
            case ScreenKind.LowHealth:
                Radial(g, width, height, Color.FromArgb(150, 0, 0), (_, de) => 0.92 * Smooth(0.5, 1.3, de));
                break;
            case ScreenKind.NightVision:
                NightVision(g, width, height);
                break;
            case ScreenKind.Cracked:
                Cracked(g, width, height, new Random(seed));
                break;
            case ScreenKind.Mud:
                Mud(g, width, height, new Random(seed));
                break;
            case ScreenKind.Ads:
                Ads(g, width, height, seed, step);
                break;
            case ScreenKind.Update:
                Update(g, width, height, step);
                break;
            case ScreenKind.Cinema:
                Cinema(g, width, height, new Random(seed));
                break;
            case ScreenKind.Snow:
                Weather(g, width, height, seed, step, snow: true);
                break;
            case ScreenKind.Rain:
                Weather(g, width, height, seed, step, snow: false);
                break;
            case ScreenKind.Battery:
                Battery(g, width, height, step);
                break;
            case ScreenKind.Reconnect:
                Reconnect(g, width, height, step);
                break;
            case ScreenKind.HotPotato:
                HotPotato(g, width, height, step);
                break;
        }
        return bmp;
    }

    private static readonly StringFormat Center = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

    /// <summary>Windows Update: the blue screen, a ring of dots and the percent.</summary>
    private static void Update(Graphics g, int w, int h, int percent)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = h / 1080f;
        using (var blue = new SolidBrush(Color.FromArgb(255, 0, 90, 158))) g.FillRectangle(blue, 0, 0, w, h);
        var c = new PointF(w / 2f, h * 0.38f);
        for (int i = 0; i < 6; i++) // the spinner, caught mid-turn: dots bunched up and fading
        {
            double a = -Math.PI / 2 + i * 0.42;
            float r = 34 * k, d = (5.5f - i * 0.4f) * k;
            using var dot = new SolidBrush(Color.FromArgb(255 - i * 30, 255, 255, 255));
            g.FillEllipse(dot, c.X + (float)Math.Cos(a) * r - d, c.Y + (float)Math.Sin(a) * r - d, 2 * d, 2 * d);
        }
        using var big = new Font("Segoe UI Light", 44 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI Light", 30 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString($"Working on updates  {Math.Clamp(percent, 0, 99)}%", big, Brushes.White, new RectangleF(0, h * 0.47f, w, 70 * k), Center);
        g.DrawString("Don't turn off your PC. This will take a while.", small, Brushes.White, new RectangleF(0, h * 0.47f + 74 * k, w, 50 * k), Center);
        g.DrawString("Your PC will restart several times. Your aim may not survive.", small, Brushes.White, new RectangleF(0, h * 0.86f, w, 50 * k), Center);
    }

    /// <summary>Cinema Mode: thick black bars, film grain and a couple of scratches in between.</summary>
    private static void Cinema(Graphics g, int w, int h, Random r)
    {
        float bar = h * 0.2f;
        g.FillRectangle(Brushes.Black, 0, 0, w, bar);
        g.FillRectangle(Brushes.Black, 0, h - bar, w, bar);
        // Grain: specks scattered over the picture area.
        int specks = (int)(w * h / 900);
        for (int i = 0; i < specks; i++)
        {
            int v = r.Next(2) == 0 ? 0 : 255;
            using var b = new SolidBrush(Color.FromArgb(r.Next(25, 70), v, v, v));
            float s = (float)Rnd(r, 1, 2.6) * h / 1080f;
            g.FillRectangle(b, (float)(r.NextDouble() * w), bar + (float)(r.NextDouble() * (h - 2 * bar)), s, s);
        }
        using (var scratch = new Pen(Color.FromArgb(60, 255, 255, 255), Math.Max(1, h / 720f)))
            for (int i = 0; i < 3; i++)
            {
                float x = (float)Rnd(r, 0.1, 0.9) * w;
                g.DrawLine(scratch, x, bar, x + (float)Rnd(r, -8, 8), h - bar);
            }
        Radial(g, w, h, Color.Black, (_, de) => 0.55 * Smooth(0.6, 1.4, de)); // vignette
    }

    /// <summary>
    /// One frame of falling snow or rain. Every flake falls a whole number of screen heights per loop, so frame
    /// <see cref="ScreenLook.Frames"/> is frame 0 again: the loop is seamless.
    /// </summary>
    private static void Weather(Graphics g, int w, int h, int seed, int frame, bool snow)
    {
        var r = new Random(seed);
        float k = h / 1080f;
        double phase = (double)frame / ScreenLook.Frames;
        int count = snow ? 420 : 520;
        using var drop = new Pen(Color.FromArgb(120, 200, 215, 235), 1.6f * k);
        for (int i = 0; i < count; i++)
        {
            double x0 = r.NextDouble(), y0 = r.NextDouble();
            int laps = snow ? r.Next(1, 3) : r.Next(3, 6); // screen heights per loop
            double depth = r.NextDouble();
            double y = (y0 + phase * laps) % 1.0;
            if (snow)
            {
                double sway = Math.Sin((phase * 2 + x0 * 7) * Math.PI * 2) * 0.012; // a whole number of sways per loop
                float x = (float)((x0 + sway) * w), py = (float)(y * h);
                float s = (float)(2 + depth * 6) * k;
                using var b = new SolidBrush(Color.FromArgb((int)(140 + depth * 115), 255, 255, 255));
                g.FillEllipse(b, x - s / 2, py - s / 2, s, s);
            }
            else
            {
                float x = (float)(x0 * w), py = (float)(y * h);
                float len = (float)(26 + depth * 40) * k;
                g.DrawLine(drop, x, py, x - len * 0.18f, py + len);
            }
        }
        if (snow) // frost creeping in from the edges, and a little snow piled at the bottom
        {
            Radial(g, w, h, Color.FromArgb(235, 245, 255), (_, de) => 0.75 * Smooth(0.85, 1.35, de));
            using var pile = new SolidBrush(Color.FromArgb(230, 250, 252, 255));
            var pts = new List<PointF> { new(0, h) };
            for (int i = 0; i <= 24; i++) pts.Add(new PointF(w * i / 24f, h - (float)(18 + r.NextDouble() * 34) * k));
            pts.Add(new PointF(w, h));
            g.FillClosedCurve(pile, pts.ToArray());
        }
        else Radial(g, w, h, Color.FromArgb(20, 30, 45), (_, de) => 0.45 * Smooth(0.5, 1.4, de));
    }

    /// <summary>Low Battery: the screen darker each step, and the battery warning in the corner.</summary>
    private static void Battery(Graphics g, int w, int h, int step)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = h / 1080f;
        int s = Math.Clamp(step, 1, LowBatteryEffect.Steps);
        using (var dim = new SolidBrush(Color.FromArgb((int)(40 + 175.0 * (s - 1) / (LowBatteryEffect.Steps - 1)), 0, 0, 0)))
            g.FillRectangle(dim, 0, 0, w, h);
        var box = new RectangleF(w - 420 * k, h - 190 * k, 390 * k, 150 * k);
        using (var bg = new SolidBrush(Color.FromArgb(250, 32, 32, 32))) g.FillRectangle(bg, box);
        using (var edge = new Pen(Color.FromArgb(255, 70, 70, 70), 1)) g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
        // The battery icon, nearly empty.
        var bat = new RectangleF(box.X + 22 * k, box.Y + 26 * k, 54 * k, 26 * k);
        using (var outline = new Pen(Color.White, 2.5f * k)) g.DrawRectangle(outline, bat.X, bat.Y, bat.Width, bat.Height);
        g.FillRectangle(Brushes.White, bat.Right, bat.Y + 8 * k, 4 * k, 10 * k);
        using (var red = new SolidBrush(Color.FromArgb(255, 232, 17, 35))) g.FillRectangle(red, bat.X + 4 * k, bat.Y + 4 * k, 6 * k, bat.Height - 8 * k);
        using var head = new Font("Segoe UI Semibold", 22 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var body = new Font("Segoe UI", 18 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var grey = new SolidBrush(Color.FromArgb(255, 200, 200, 200));
        int percent = 6 - s;
        g.DrawString("Battery is very low", head, Brushes.White, box.X + 92 * k, box.Y + 20 * k);
        g.DrawString($"{percent}% remaining. Plug in your PC now,\nor it will go to sleep mid-round.", body, grey, box.X + 22 * k, box.Y + 70 * k);
    }

    /// <summary>The disconnect safeguard: a banner at the top with the time left to reconnect.</summary>
    private static void Reconnect(Graphics g, int w, int h, int secondsLeft)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = h / 1080f;
        var box = new RectangleF(w / 2f - 430 * k, 70 * k, 860 * k, 150 * k);
        using (var bg = new SolidBrush(Color.FromArgb(240, 18, 20, 26))) g.FillRectangle(bg, box);
        using (var edge = new SolidBrush(Color.FromArgb(255, 255, 176, 32))) g.FillRectangle(edge, box.X, box.Y, 10 * k, box.Height);
        using var big = new Font("Segoe UI", 44 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 22 * k, FontStyle.Regular, GraphicsUnit.Pixel);
        using var amber = new SolidBrush(Color.FromArgb(255, 255, 176, 32));
        using var grey = new SolidBrush(Color.FromArgb(255, 200, 204, 212));
        int s = Math.Max(0, secondsLeft);
        g.DrawString($"RECONNECT NOW  {s / 60}:{s % 60:00}", big, amber, new RectangleF(box.X + 36 * k, box.Y + 18 * k, box.Width - 50 * k, 62 * k));
        g.DrawString("Press Reconnect in the main menu before the time runs out.", small, grey,
            new RectangleF(box.X + 38 * k, box.Y + 88 * k, box.Width - 60 * k, 50 * k));
    }

    /// <summary>Hot Potato: a small glowing countdown just under the crosshair.</summary>
    private static void HotPotato(Graphics g, int w, int h, int secondsLeft)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = h / 1080f;
        var c = new PointF(w / 2f, h / 2f + 110 * k);
        float r = 44 * k;
        using (var glow = new SolidBrush(Color.FromArgb(200, secondsLeft <= 1 ? 230 : 240, secondsLeft <= 1 ? 40 : 120, 20)))
            g.FillEllipse(glow, c.X - r, c.Y - r, 2 * r, 2 * r);
        using var big = new Font("Segoe UI", 40 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 18 * k, FontStyle.Bold, GraphicsUnit.Pixel);
        g.DrawString(secondsLeft <= 0 ? "!" : secondsLeft.ToString(System.Globalization.CultureInfo.InvariantCulture), big, Brushes.White,
            new RectangleF(c.X - r, c.Y - r, 2 * r, 2 * r), Center);
        using var shadow = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
        g.DrawString("HOT POTATO: switch weapons!", small, shadow, new RectangleF(c.X - 200 * k + 2, c.Y + r + 6 * k + 2, 400 * k, 30 * k), Center);
        g.DrawString("HOT POTATO: switch weapons!", small, Brushes.White, new RectangleF(c.X - 200 * k, c.Y + r + 6 * k, 400 * k, 30 * k), Center);
    }

    public static byte[] Png(ScreenKind kind, int seed, int step, int width, int height)
    {
        using var bmp = Paint(kind, seed, step, width, height);
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }

    private static double Smooth(double a, double b, double x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>
    /// A colour whose opacity depends on the distance from the centre, worked out at a quarter of the size and scaled
    /// up (it is smooth anyway). dc: distance in half-heights (a circle); de: distance in half-sizes (an ellipse that
    /// reaches 1 at the edges' middles).
    /// </summary>
    private static void Radial(Graphics g, int w, int h, Color color, Func<double, double, double> alpha)
    {
        int sw = Math.Max(8, w / 4), sh = Math.Max(8, h / 4);
        using var small = new Bitmap(sw, sh, PixelFormat.Format32bppArgb);
        var data = small.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new int[sw];
            for (int y = 0; y < sh; y++)
            {
                double ny = (y + 0.5 - sh / 2.0) / (sh / 2.0);
                for (int x = 0; x < sw; x++)
                {
                    double nx = (x + 0.5 - sw / 2.0) / (sw / 2.0);
                    double dc = Math.Sqrt(Math.Pow(nx * sw / (double)sh, 2) + ny * ny);
                    double de = Math.Sqrt(nx * nx + ny * ny);
                    var a = (int)Math.Round(255 * Math.Clamp(alpha(dc, de), 0, 1));
                    row[x] = (a << 24) | (color.R << 16) | (color.G << 8) | color.B;
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, data.Scan0 + y * data.Stride, sw);
            }
        }
        finally { small.UnlockBits(data); }
        g.InterpolationMode = InterpolationMode.HighQualityBilinear;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(small, new Rectangle(0, 0, w, h));
    }

    private static void NightVision(Graphics g, int w, int h)
    {
        using (var tint = new SolidBrush(Color.FromArgb(95, 30, 255, 70))) g.FillRectangle(tint, 0, 0, w, h);
        Radial(g, w, h, Color.FromArgb(0, 18, 4), (_, de) => 0.9 * Smooth(0.75, 1.35, de));
        using var line = new SolidBrush(Color.FromArgb(45, 0, 0, 0));
        var gap = Math.Max(3, h / 270);
        for (int y = 0; y < h; y += gap) g.FillRectangle(line, 0, y, w, Math.Max(1, gap / 3));
    }

    private static double Rnd(Random r, double a, double b) => a + r.NextDouble() * (b - a);

    private static void Cracked(Graphics g, int w, int h, Random r)
    {
        var impact = new PointF((float)Rnd(r, 0.3, 0.7) * w, (float)Rnd(r, 0.3, 0.7) * h);
        float k = h / 1080f;
        using var shadow = new Pen(Color.FromArgb(110, 0, 0, 0), 4.2f * k) { LineJoin = LineJoin.Round };
        using var glass = new Pen(Color.FromArgb(225, 235, 245, 255), 1.7f * k) { LineJoin = LineJoin.Round };
        using var thin = new Pen(Color.FromArgb(160, 235, 245, 255), 1.1f * k) { LineJoin = LineJoin.Round };

        void Line(IReadOnlyList<PointF> pts, Pen top)
        {
            if (pts.Count < 2) return;
            var a = pts.ToArray();
            g.DrawLines(shadow, a);
            g.DrawLines(top, a);
        }

        List<PointF> Ray(PointF from, double angle, double length, double wobble)
        {
            var pts = new List<PointF> { from };
            double done = 0, x = from.X, y = from.Y;
            while (done < length)
            {
                var step = Rnd(r, 22, 60) * k;
                angle += Rnd(r, -wobble, wobble);
                x += Math.Cos(angle) * step;
                y += Math.Sin(angle) * step;
                done += step;
                pts.Add(new PointF((float)x, (float)y));
            }
            return pts;
        }

        int n = r.Next(11, 16);
        double start = Rnd(r, 0, Math.PI * 2);
        var rays = new List<List<PointF>>();
        for (int i = 0; i < n; i++)
        {
            var angle = start + i * Math.PI * 2 / n + Rnd(r, -0.2, 0.2);
            var ray = Ray(impact, angle, Rnd(r, 0.35, 0.95) * Math.Max(w, h), 0.22);
            rays.Add(ray);
            Line(ray, glass);
            for (int b = 1; b < ray.Count - 2; b++)
                if (r.NextDouble() < 0.18)
                    Line(Ray(ray[b], angle + (r.Next(2) == 0 ? -1 : 1) * Rnd(r, 0.4, 1.0), Rnd(r, 0.05, 0.2) * h, 0.3), thin);
        }
        // Rings: jagged lines joining neighbouring rays close to the impact.
        foreach (var ring in new[] { Rnd(r, 30, 60) * k, Rnd(r, 90, 160) * k })
        {
            var pts = rays.Select(ray => PointAt(ray, ring * Rnd(r, 0.8, 1.25))).ToList();
            for (int i = 0; i < pts.Count; i++)
                if (r.NextDouble() < 0.8) Line(new[] { pts[i], pts[(i + 1) % pts.Count] }, thin);
        }
        using var shine = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
        var s = 16 * k;
        g.FillEllipse(shine, impact.X - s, impact.Y - s, 2 * s, 2 * s);
    }

    private static PointF PointAt(List<PointF> ray, double distance)
    {
        double done = 0;
        for (int i = 1; i < ray.Count; i++)
        {
            var dx = ray[i].X - ray[i - 1].X;
            var dy = ray[i].Y - ray[i - 1].Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (done + len >= distance)
            {
                var f = (float)((distance - done) / len);
                return new PointF(ray[i - 1].X + dx * f, ray[i - 1].Y + dy * f);
            }
            done += len;
        }
        return ray[^1];
    }

    private static void Mud(Graphics g, int w, int h, Random r)
    {
        int blobs = r.Next(6, 10);
        for (int i = 0; i < blobs; i++)
        {
            var cx = Rnd(r, 0.05, 0.95) * w;
            var cy = Rnd(r, 0.05, 0.85) * h;
            var s = Rnd(r, 0.06, 0.16) * h;
            var c = Color.FromArgb(r.Next(228, 246), r.Next(70, 98), r.Next(46, 64), r.Next(22, 36));
            using var brush = new SolidBrush(c);
            int parts = r.Next(6, 11);
            for (int p = 0; p < parts; p++)
            {
                var ps = s * Rnd(r, 0.4, 1.0);
                var ox = Rnd(r, -0.6, 0.6) * s;
                var oy = Rnd(r, -0.5, 0.5) * s;
                g.FillEllipse(brush, (float)(cx + ox - ps / 2), (float)(cy + oy - ps / 2), (float)ps, (float)(ps * Rnd(r, 0.8, 1.2)));
            }
            int drips = r.Next(1, 4);
            for (int d = 0; d < drips; d++)
            {
                var dw = s * Rnd(r, 0.08, 0.14);
                var dx = cx + Rnd(r, -0.4, 0.4) * s;
                var len = s * Rnd(r, 0.5, 1.4);
                g.FillRectangle(brush, (float)(dx - dw / 2), (float)cy, (float)dw, (float)len);
                g.FillEllipse(brush, (float)(dx - dw * 0.8), (float)(cy + len - dw * 0.8), (float)(dw * 1.6), (float)(dw * 1.6));
            }
            for (int sp = 0; sp < 8; sp++)
            {
                var ss = s * Rnd(r, 0.03, 0.09);
                var a = Rnd(r, 0, Math.PI * 2);
                var dist = s * Rnd(r, 0.7, 1.5);
                g.FillEllipse(brush, (float)(cx + Math.Cos(a) * dist - ss), (float)(cy + Math.Sin(a) * dist - ss), (float)(2 * ss), (float)(2 * ss));
            }
        }
    }

    /// <summary>Fake ads: (title bar, headline, small print, button).</summary>
    public static readonly (string Title, string Headline, string Small, string Button)[] AdTexts =
    {
        ("Congratulations!", "You are the 1,000,000th visitor!", "Claim your FREE Dragon Lore now", "CLAIM"),
        ("Warning", "Your PC has 3 viruses", "Click here to remove them (trust us)", "CLEAN NOW"),
        ("Hot deal", "HOT NADES IN YOUR AREA", "Single smokes looking for a lineup", "MEET THEM"),
        ("Download", "Download more FPS", "Instant +300 frames, no catch", "DOWNLOAD"),
        ("Coach", "One weird trick to hit your shots", "Pros hate him", "LEARN MORE"),
        ("Rank up", "Global Elite in 24 hours", "Guaranteed or your elo back", "START"),
        ("Message", "Mom: dinner is ready", "Come down NOW", "OK MOM"),
        ("Free skins", "FREE SKINS!!! (not a scam)", "Just enter your password below", "GET SKINS"),
        ("Update", "Windows is updating", "Do not turn off your aim", "LATER"),
        ("Travel", "Visit beautiful Dust II", "Long A is lovely this time of year", "BOOK NOW"),
        ("Support", "Is your mouse still plugged in?", "Your aim suggests it is not", "CHECK"),
        ("Offer", "Buy one AWP, get one free", "Offer valid in a parallel universe", "BUY"),
    };

    private static readonly Color[] AdBars =
    {
        Color.FromArgb(0, 92, 200), Color.FromArgb(205, 0, 95), Color.FromArgb(230, 120, 0),
        Color.FromArgb(20, 140, 60), Color.FromArgb(110, 40, 190),
    };

    private static void Ads(Graphics g, int w, int h, int seed, int step)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        float k = h / 1080f;
        var order = Enumerable.Range(0, AdTexts.Length).OrderBy(i => new Random(seed + i * 104729).Next()).ToList();
        for (int i = 0; i < Math.Max(0, step); i++)
        {
            var r = new Random(unchecked(seed + i * 7919));
            var (title, headline, small, button) = AdTexts[order[i % order.Count]];
            float aw = 430 * k, ah = 250 * k;
            float x = (float)Rnd(r, 0.02, 0.98) * (w - aw), y = (float)Rnd(r, 0.03, 0.97) * (h - ah);
            var bar = AdBars[r.Next(AdBars.Length)];

            using (var shade = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) g.FillRectangle(shade, x + 8 * k, y + 8 * k, aw, ah);
            using (var body = new SolidBrush(Color.FromArgb(250, 246, 246, 246))) g.FillRectangle(body, x, y, aw, ah);
            using (var barBrush = new SolidBrush(bar)) g.FillRectangle(barBrush, x, y, aw, 34 * k);
            using (var edge = new Pen(Color.FromArgb(255, 120, 120, 120), 1)) g.DrawRectangle(edge, x, y, aw, ah);

            using var titleFont = new Font("Segoe UI", 13 * k, FontStyle.Bold, GraphicsUnit.Pixel);
            using var headFont = new Font("Segoe UI", 27 * k, FontStyle.Bold, GraphicsUnit.Pixel);
            using var smallFont = new Font("Segoe UI", 15 * k, FontStyle.Regular, GraphicsUnit.Pixel);
            using var buttonFont = new Font("Segoe UI", 17 * k, FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString(title, titleFont, Brushes.White, x + 10 * k, y + 9 * k);
            using (var close = new SolidBrush(Color.FromArgb(220, 40, 40))) g.FillRectangle(close, x + aw - 34 * k, y, 34 * k, 34 * k);
            g.DrawString("X", titleFont, Brushes.White, x + aw - 23 * k, y + 9 * k);
            using (var ink = new SolidBrush(Color.FromArgb(20, 20, 20)))
                g.DrawString(headline, headFont, ink, new RectangleF(x + 16 * k, y + 46 * k, aw - 32 * k, 76 * k));
            using (var grey = new SolidBrush(Color.FromArgb(90, 90, 90)))
                g.DrawString(small, smallFont, grey, new RectangleF(x + 16 * k, y + 126 * k, aw - 32 * k, 44 * k));
            var btn = new RectangleF(x + aw / 2 - 90 * k, y + ah - 62 * k, 180 * k, 42 * k);
            using (var gold = new SolidBrush(Color.FromArgb(255, 200, 0))) g.FillRectangle(gold, btn);
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using (var ink2 = new SolidBrush(Color.FromArgb(25, 25, 25))) g.DrawString(button, buttonFont, ink2, btn, center);
        }
    }
}
