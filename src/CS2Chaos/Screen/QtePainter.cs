using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using CS2Chaos.Effects;

namespace CS2Chaos.Screen;

/// <summary>
/// Paints a quick-time event panel (GDI+, straight alpha) for the window over the game. Designed at
/// <see cref="Width"/> × <see cref="Height"/> (1080p) and scaled to the size asked for. Press and Mash are a console
/// prompt: a round button with the key; Virus Alert is a fake security pop-up with a distorted code to type.
/// </summary>
public static class QtePainter
{
    public const int Width = 760, Height = 340;

    private static readonly Color Ink = Color.FromArgb(235, 12, 14, 20);
    private static readonly Color Paper = Color.FromArgb(244, 246, 250);
    private static readonly Color Dim = Color.FromArgb(150, 160, 175);
    private static readonly Color Go = Color.FromArgb(70, 220, 120);
    private static readonly Color Bad = Color.FromArgb(240, 70, 60);
    private static readonly Color Warn = Color.FromArgb(255, 176, 32);

    public static Bitmap Paint(QteView v, int width, int height)
    {
        var bmp = new Bitmap(Math.Max(1, width), Math.Max(1, height), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        g.ScaleTransform(width / (float)Width, height / (float)Height);
        if (v.Kind == "captcha") Captcha(g, v);
        else if (v.Kind == "human") Human(g, v);
        else if (v.Kind == "simon") Simon(g, v);
        else if (v.Kind == "maths") Maths(g, v);
        else if (v.Kind == "terms") Terms(g, v);
        else if (v.Kind == "typing") Typing(g, v);
        else if (v.Kind == "rhythm") Rhythm(g, v);
        else Prompt(g, v);
        return bmp;
    }

    private static void Prompt(Graphics g, QteView v)
    {
        using (var panel = Rounded(new RectangleF(20, 10, Width - 40, Height - 20), 22))
        using (var fill = new SolidBrush(Ink))
            g.FillPath(fill, panel);

        if (v.State != "running") { Result(g, v, new RectangleF(20, 10, Width - 40, Height - 20)); return; }

        using var title = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel);
        using var key = new Font("Segoe UI", 88, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 24, FontStyle.Bold, GraphicsUnit.Pixel);
        using var paper = new SolidBrush(Paper);
        using var dim = new SolidBrush(Dim);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

        g.DrawString(v.Title, title, paper, new RectangleF(40, 30, 280, 60), new StringFormat { LineAlignment = StringAlignment.Center });

        // The button: a ring that pulses with the clock, the key in the middle.
        var c = new PointF(Width / 2f + 60, 160);
        float r = 92;
        using (var face = new SolidBrush(Color.FromArgb(255, 30, 34, 46))) g.FillEllipse(face, c.X - r, c.Y - r, 2 * r, 2 * r);
        using (var ring = new Pen(Paper, 8)) g.DrawEllipse(ring, c.X - r, c.Y - r, 2 * r, 2 * r);
        float frac = (float)(v.TimeTotal > 0 ? Math.Clamp(v.TimeLeft / v.TimeTotal, 0, 1) : 0);
        using (var arc = new Pen(frac > 0.35f ? Warn : Bad, 10) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            if (frac > 0) g.DrawArc(arc, c.X - r - 14, c.Y - r - 14, 2 * r + 28, 2 * r + 28, -90, 360 * frac);
        g.DrawString(v.Prompt, key, paper, new RectangleF(c.X - r, c.Y - r + 4, 2 * r, 2 * r), center);

        if (v.Kind == "mash")
        {
            g.DrawString($"{v.Count} / {v.Target}", small, paper, new RectangleF(40, 100, 260, 40), new StringFormat());
            var bar = new RectangleF(40, 150, 220, 20);
            using (var back = new SolidBrush(Color.FromArgb(70, 255, 255, 255))) g.FillRectangle(back, bar);
            using (var go = new SolidBrush(Go)) g.FillRectangle(go, bar.X, bar.Y, bar.Width * Math.Min(1f, v.Count / (float)Math.Max(1, v.Target)), bar.Height);
            g.DrawString("as fast as you can", small, dim, new RectangleF(40, 190, 300, 40), new StringFormat());
        }
        else
        {
            for (int i = 0; i < v.Target; i++)
            {
                using var pip = new SolidBrush(i < v.Count ? Go : Color.FromArgb(80, 255, 255, 255));
                g.FillEllipse(pip, 44 + i * 40, 116, 26, 26);
            }
            g.DrawString("wrong key = disconnect", small, dim, new RectangleF(40, 170, 320, 40), new StringFormat());
        }
        g.DrawString($"{v.TimeLeft:0.0}s", small, paper, new RectangleF(40, 250, 200, 40), new StringFormat());
    }

    private static void Captcha(Graphics g, QteView v)
    {
        var box = new RectangleF(20, 10, Width - 40, Height - 20);
        using (var panel = Rounded(box, 8))
        using (var fill = new SolidBrush(Color.FromArgb(252, 240, 241, 244)))
            g.FillPath(fill, panel);

        // Title bar.
        using (var bar = Rounded(new RectangleF(box.X, box.Y, box.Width, 50), 8))
        using (var red = new SolidBrush(Color.FromArgb(255, 200, 32, 38)))
            g.FillPath(red, bar);
        using (var red = new SolidBrush(Color.FromArgb(255, 200, 32, 38))) g.FillRectangle(red, box.X, box.Y + 30, box.Width, 20);
        using var titleFont = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var textFont = new Font("Segoe UI", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        using var codeFont = new Font("Consolas", 46, FontStyle.Bold, GraphicsUnit.Pixel);
        using var typedFont = new Font("Consolas", 36, FontStyle.Bold, GraphicsUnit.Pixel);
        using var white = new SolidBrush(Color.White);
        using var dark = new SolidBrush(Color.FromArgb(30, 32, 38));
        WarningSign(g, new PointF(box.X + 30, box.Y + 25), 15);
        g.DrawString(v.Title, titleFont, white, new RectangleF(box.X + 56, box.Y, box.Width - 70, 50), new StringFormat { LineAlignment = StringAlignment.Center });

        if (v.State != "running") { Result(g, v, new RectangleF(box.X, box.Y + 50, box.Width, box.Height - 50), light: true); return; }

        g.DrawString(v.Text, textFont, dark, new RectangleF(box.X + 24, box.Y + 62, box.Width - 48, 52));

        // The code, captcha-style: each letter tilted and shifted, with noise lines.
        var codeRect = new RectangleF(box.X + 24, box.Y + 122, 330, 90);
        using (var cb = new SolidBrush(Color.FromArgb(255, 226, 230, 238))) g.FillRectangle(cb, codeRect);
        var rng = new Random(v.Prompt.GetHashCode() ^ 0x5EED);
        for (int i = 0; i < 6; i++)
        {
            using var noise = new Pen(Color.FromArgb(120, rng.Next(80, 200), rng.Next(80, 200), rng.Next(80, 200)), 2);
            g.DrawLine(noise, codeRect.Left, codeRect.Top + rng.Next((int)codeRect.Height), codeRect.Right, codeRect.Top + rng.Next((int)codeRect.Height));
        }
        for (int i = 0; i < v.Prompt.Length; i++)
        {
            var state = g.Save();
            g.TranslateTransform(codeRect.Left + 38 + i * 60, codeRect.Top + 45 + rng.Next(-8, 9));
            g.RotateTransform(rng.Next(-22, 23));
            using var ink = new SolidBrush(Color.FromArgb(255, rng.Next(20, 90), rng.Next(20, 90), rng.Next(60, 140)));
            g.DrawString(v.Prompt[i].ToString(), codeFont, ink, new PointF(-18, -30));
            g.Restore(state);
        }

        // What has been typed, in an input box with a caret.
        var input = new RectangleF(box.X + 378, box.Y + 122, box.Width - 402, 90);
        using (var ib = new SolidBrush(Color.White)) g.FillRectangle(ib, input);
        using (var edge = new Pen(Color.FromArgb(255, 40, 110, 220), 3)) g.DrawRectangle(edge, input.X, input.Y, input.Width, input.Height);
        string shown = v.Typed + (v.Typed.Length < v.Target ? "_" : "");
        g.DrawString(shown, typedFont, dark, new RectangleF(input.X + 16, input.Y, input.Width - 20, input.Height), new StringFormat { LineAlignment = StringAlignment.Center });

        // Time left.
        var track = new RectangleF(box.X + 24, box.Bottom - 46, box.Width - 48, 14);
        float frac = (float)(v.TimeTotal > 0 ? Math.Clamp(v.TimeLeft / v.TimeTotal, 0, 1) : 0);
        using (var back = new SolidBrush(Color.FromArgb(255, 210, 214, 222))) g.FillRectangle(back, track);
        using (var left = new SolidBrush(frac > 0.35f ? Color.FromArgb(255, 40, 110, 220) : Bad)) g.FillRectangle(left, track.X, track.Y, track.Width * frac, track.Height);
        g.DrawString($"{v.TimeLeft:0}s", textFont, dark, new RectangleF(track.Right - 60, track.Y - 26, 60, 24), new StringFormat { Alignment = StringAlignment.Far });
    }

    private static readonly Color Blue = Color.FromArgb(255, 74, 144, 226);

    /// <summary>Prove You're Human: a picture-captcha card, the question on the left and a 3×3 grid on the right.</summary>
    private static void Human(Graphics g, QteView v)
    {
        var box = new RectangleF(20, 10, Width - 40, Height - 20);
        using (var panel = Rounded(box, 6))
        using (var fill = new SolidBrush(Color.FromArgb(252, 255, 255, 255)))
            g.FillPath(fill, panel);
        using (var edge = new Pen(Color.FromArgb(255, 210, 212, 216), 2))
        using (var panel = Rounded(box, 6))
            g.DrawPath(edge, panel);

        if (v.State != "running") { Result(g, v, box, light: true); return; }

        using var white = new SolidBrush(Color.White);
        using var dark = new SolidBrush(Color.FromArgb(40, 42, 48));
        using var grey = new SolidBrush(Color.FromArgb(110, 114, 122));
        using var small = new Font("Segoe UI", 19, FontStyle.Regular, GraphicsUnit.Pixel);
        using var thing = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel);
        using var hint = new Font("Segoe UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        using var button = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
        var left = new StringFormat { LineAlignment = StringAlignment.Center };

        // The question.
        var head = new RectangleF(box.X + 14, box.Y + 14, 382, 140);
        using (var b = new SolidBrush(Blue)) g.FillRectangle(b, head);
        g.DrawString(v.Title, small, white, new RectangleF(head.X + 20, head.Y + 14, head.Width - 30, 30), left);
        g.DrawString(v.Prompt, thing, white, new RectangleF(head.X + 18, head.Y + 44, head.Width - 30, 56), left);
        g.DrawString("Fail and you're disconnected.", hint, white, new RectangleF(head.X + 20, head.Y + 100, head.Width - 30, 28), left);

        g.DrawString("Press 1-9 to pick squares, Enter to verify.", hint, dark, new RectangleF(head.X + 2, head.Bottom + 10, head.Width, 28), left);
        if (v.Count > 1)
        {
            using var red = new SolidBrush(Color.FromArgb(255, 210, 40, 40));
            g.DrawString("Please try again.", hint, red, new RectangleF(head.X + 2, head.Bottom + 40, head.Width, 28), left);
        }

        // Time left, and the verify button.
        var track = new RectangleF(head.X, box.Bottom - 40, 240, 10);
        float frac = (float)(v.TimeTotal > 0 ? Math.Clamp(v.TimeLeft / v.TimeTotal, 0, 1) : 0);
        using (var back = new SolidBrush(Color.FromArgb(255, 224, 226, 230))) g.FillRectangle(back, track);
        using (var bar = new SolidBrush(frac > 0.35f ? Blue : Bad)) g.FillRectangle(bar, track.X, track.Y, track.Width * frac, track.Height);
        g.DrawString($"{v.TimeLeft:0}s", hint, grey, new RectangleF(track.X, track.Y - 30, 100, 26), left);
        var verify = new RectangleF(head.Right - 120, box.Bottom - 62, 120, 44);
        using (var b = new SolidBrush(Blue)) g.FillRectangle(b, verify);
        g.DrawString("VERIFY", button, white, verify, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });

        // The grid.
        const float tile = 94, gap = 4;
        float gx = box.Right - 14 - 3 * tile - 2 * gap, gy = box.Y + (box.Height - 3 * tile - 2 * gap) / 2;
        using var symbol = new Font("Segoe UI Symbol", 56, FontStyle.Regular, GraphicsUnit.Pixel);
        using var number = new Font("Segoe UI", 16, FontStyle.Bold, GraphicsUnit.Pixel);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        for (int i = 0; i < Math.Min(9, v.Text.Length); i++)
        {
            bool picked = i < v.Typed.Length && v.Typed[i] == '1';
            var r = new RectangleF(gx + (i % 3) * (tile + gap), gy + (i / 3) * (tile + gap), tile, tile);
            if (picked) r.Inflate(-9, -9);
            // A "photo": a soft two-tone background that differs per tile and attempt, the symbol slightly turned.
            var rng = new Random(HashCode.Combine(v.Id, v.Count, i));
            var top = Color.FromArgb(255, rng.Next(150, 230), rng.Next(160, 230), rng.Next(170, 240));
            var bottom = Color.FromArgb(255, rng.Next(90, 170), rng.Next(110, 170), rng.Next(90, 160));
            using (var bg = new LinearGradientBrush(r, top, bottom, 90f)) g.FillRectangle(bg, r);
            var state = g.Save();
            g.TranslateTransform(r.X + r.Width / 2 + rng.Next(-8, 9), r.Y + r.Height / 2 + rng.Next(-6, 7));
            g.RotateTransform(rng.Next(-25, 26));
            float s = picked ? 0.8f : 1f;
            g.ScaleTransform(s, s);
            using (var ink = new SolidBrush(Color.FromArgb(255, rng.Next(15, 70), rng.Next(15, 70), rng.Next(25, 90))))
                g.DrawString(v.Text[i].ToString(), symbol, ink, new RectangleF(-50, -50, 100, 100), center);
            g.Restore(state);

            // The key that picks it, and a check once picked.
            var badge = new RectangleF(r.Right - 24, r.Bottom - 24, 20, 20);
            using (var bb = new SolidBrush(Color.FromArgb(170, 0, 0, 0))) g.FillRectangle(bb, badge);
            g.DrawString((i + 1).ToString(), number, white, badge, center);
            if (picked)
            {
                var c = new RectangleF(r.X - 9, r.Y - 9, 26, 26);
                using (var b = new SolidBrush(Blue)) g.FillEllipse(b, c);
                using var tick = new Pen(Color.White, 3.5f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(tick, new[] { new PointF(c.X + 7, c.Y + 13.5f), new PointF(c.X + 11.5f, c.Y + 18), new PointF(c.X + 19.5f, c.Y + 9) });
            }
        }
    }

    private static readonly StringFormat Centered = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    private static readonly StringFormat MiddleLeft = new() { LineAlignment = StringAlignment.Center };

    private static float Frac(QteView v) => (float)(v.TimeTotal > 0 ? Math.Clamp(v.TimeLeft / v.TimeTotal, 0, 1) : 0);

    /// <summary>The dark rounded panel of the console-style events; false when the result was drawn instead.</summary>
    private static bool DarkPanel(Graphics g, QteView v)
    {
        var box = new RectangleF(20, 10, Width - 40, Height - 20);
        using (var panel = Rounded(box, 22))
        using (var fill = new SolidBrush(Ink))
            g.FillPath(fill, panel);
        if (v.State == "running") return true;
        Result(g, v, box);
        return false;
    }

    private static void TimerBar(Graphics g, QteView v, RectangleF track, Color full, Color back)
    {
        float frac = Frac(v);
        using (var b = new SolidBrush(back)) g.FillRectangle(b, track);
        using (var f = new SolidBrush(frac > 0.35f ? full : Bad)) g.FillRectangle(f, track.X, track.Y, track.Width * frac, track.Height);
    }

    /// <summary>Simon Says: a D-pad that flashes the sequence, then lights up as it is repeated.</summary>
    private static void Simon(Graphics g, QteView v)
    {
        if (!DarkPanel(g, v)) return;
        using var title = new Font("Segoe UI", 40, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var paper = new SolidBrush(Paper);
        using var dim = new SolidBrush(Dim);
        bool watching = v.Count != -1;
        g.DrawString(v.Title, title, paper, new RectangleF(44, 30, 380, 60), MiddleLeft);
        g.DrawString(watching ? "watch the arrows…" : "your turn: arrows or WASD", small, watching ? dim : paper, new RectangleF(46, 92, 380, 34), MiddleLeft);

        for (int i = 0; i < v.Target; i++)
        {
            bool done = i < v.Typed.Length;
            using var pip = new SolidBrush(done ? Go : Color.FromArgb(80, 255, 255, 255));
            g.FillEllipse(pip, 48 + i * 38, 150, 24, 24);
        }
        if (!watching)
        {
            TimerBar(g, v, new RectangleF(48, 214, 300, 12), Warn, Color.FromArgb(60, 255, 255, 255));
            g.DrawString($"{v.TimeLeft:0.0}s", small, paper, new RectangleF(44, 240, 200, 40), MiddleLeft);
        }

        // The pad: which arrow is lit. Watching: the one shown (none during the gap); repeating: the last one entered.
        char lit = watching ? (v.Count >= 0 && v.Count < v.Prompt.Length ? v.Prompt[v.Count] : ' ')
                            : (v.Typed.Length > 0 ? v.Typed[^1] : ' ');
        var c = new PointF(560, 170);
        const float s = 78, gap = 6;
        foreach (var (dir, dx, dy) in new[] { ('U', 0, -1), ('L', -1, 0), ('R', 1, 0), ('D', 0, 1) })
        {
            var r = new RectangleF(c.X - s / 2 + dx * (s + gap), c.Y - s / 2 + dy * (s + gap), s, s);
            bool on = dir == lit;
            using (var face = Rounded(r, 14))
            using (var fill = new SolidBrush(on ? (watching ? Warn : Go) : Color.FromArgb(255, 34, 38, 52)))
                g.FillPath(fill, face);
            float a = s * 0.26f;
            var mid = new PointF(r.X + s / 2, r.Y + s / 2);
            PointF P(float x, float y) => new(mid.X + x * a, mid.Y + y * a);
            var tri = dir switch
            {
                'U' => new[] { P(0, -1), P(1, 0.7f), P(-1, 0.7f) },
                'D' => new[] { P(0, 1), P(1, -0.7f), P(-1, -0.7f) },
                'L' => new[] { P(-1, 0), P(0.7f, -1), P(0.7f, 1) },
                _ => new[] { P(1, 0), P(-0.7f, -1), P(-0.7f, 1) },
            };
            using var ink = new SolidBrush(on ? Color.FromArgb(255, 20, 22, 30) : Paper);
            g.FillPolygon(ink, tri);
        }
    }

    /// <summary>Quick Maths: a sum on lined school paper, the answer written in blue ink.</summary>
    private static void Maths(Graphics g, QteView v)
    {
        var box = new RectangleF(20, 10, Width - 40, Height - 20);
        using (var panel = Rounded(box, 6))
        using (var fill = new SolidBrush(Color.FromArgb(252, 255, 255, 255)))
            g.FillPath(fill, panel);
        if (v.State != "running") { Result(g, v, box, light: true); return; }
        using (var line = new Pen(Color.FromArgb(255, 170, 200, 235), 1.5f))
            for (float y = box.Y + 64; y < box.Bottom - 8; y += 34) g.DrawLine(line, box.X + 6, y, box.Right - 6, y);
        using (var margin = new Pen(Color.FromArgb(255, 230, 110, 110), 2))
            g.DrawLine(margin, box.X + 70, box.Y + 4, box.X + 70, box.Bottom - 4);

        using var hand = new Font("Segoe Print", 26, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sum = new Font("Segoe Print", 64, FontStyle.Bold, GraphicsUnit.Pixel);
        using var pencil = new SolidBrush(Color.FromArgb(255, 60, 60, 66));
        using var ink = new SolidBrush(Color.FromArgb(255, 30, 70, 200));
        g.DrawString("Quick maths", hand, pencil, new RectangleF(box.X + 86, box.Y + 10, 300, 50), MiddleLeft);
        g.DrawString($"{v.Count + 1} of {v.Target}", hand, pencil, new RectangleF(box.Right - 200, box.Y + 10, 180, 50),
            new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center });

        var q = new RectangleF(box.X + 86, box.Y + 80, 600, 110);
        var size = g.MeasureString(v.Prompt, sum);
        g.DrawString(v.Prompt, sum, pencil, q, MiddleLeft);
        var answer = new RectangleF(q.X + size.Width - 6, q.Y, 220, q.Height);
        g.DrawString(v.Typed.Length > 0 ? v.Typed : "?", sum, v.Typed.Length > 0 ? ink : pencil, answer, MiddleLeft);

        TimerBar(g, v, new RectangleF(box.X + 86, box.Bottom - 50, 420, 12), Color.FromArgb(255, 30, 70, 200), Color.FromArgb(255, 225, 230, 238));
        using var small = new Font("Segoe UI", 18, FontStyle.Regular, GraphicsUnit.Pixel);
        g.DrawString($"{v.TimeLeft:0}s   type the answer", small, pencil, new RectangleF(box.X + 520, box.Bottom - 64, 220, 40), MiddleLeft);
    }

    private static readonly string[] Legalese =
    {
        "the user hereby agrees", "notwithstanding the foregoing", "all skins remain property of", "in perpetuity throughout the universe",
        "the licensee shall not", "including but not limited to", "any rank lost while", "binding arbitration in",
        "subject to section 14(b)", "the party of the first part", "waives all claims to", "warranty of aim",
        "for the avoidance of doubt", "whereas the streamer", "no refunds on", "chat reserves the right to",
    };

    /// <summary>Accept the Terms: a Windows-style dialog with a wall of legal text and a scroll bar.</summary>
    private static void Terms(Graphics g, QteView v)
    {
        var box = new RectangleF(20, 10, Width - 40, Height - 20);
        using (var fill = new SolidBrush(Color.FromArgb(252, 243, 243, 243))) g.FillRectangle(fill, box);
        using (var edge = new Pen(Color.FromArgb(255, 120, 120, 120))) g.DrawRectangle(edge, box.X, box.Y, box.Width, box.Height);
        using var titleFont = new Font("Segoe UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        using var text = new Font("Segoe UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
        using var button = new Font("Segoe UI", 17, FontStyle.Regular, GraphicsUnit.Pixel);
        using var dark = new SolidBrush(Color.FromArgb(255, 25, 25, 25));
        using var grey = new SolidBrush(Color.FromArgb(255, 150, 150, 150));
        g.DrawString(v.Title, titleFont, dark, new RectangleF(box.X + 14, box.Y + 4, box.Width - 60, 32), MiddleLeft);
        g.DrawString("✕", titleFont, dark, new RectangleF(box.Right - 40, box.Y + 4, 30, 32), Centered);
        if (v.State != "running") { Result(g, v, new RectangleF(box.X, box.Y + 36, box.Width, box.Height - 36), light: true); return; }

        // The text box, scrolled to the page.
        var area = new RectangleF(box.X + 14, box.Y + 40, box.Width - 28, 196);
        using (var white = new SolidBrush(Color.White)) g.FillRectangle(white, area);
        using (var edge = new Pen(Color.FromArgb(255, 170, 170, 170))) g.DrawRectangle(edge, area.X, area.Y, area.Width, area.Height);
        var state = g.Save();
        g.SetClip(area);
        int first = v.Count * 9;
        for (int line = 0; line < 12; line++)
        {
            int n = first + line;
            var r = new Random(n * 7919 + 11);
            var words = string.Join(" ", Enumerable.Range(0, 4).Select(_ => Legalese[r.Next(Legalese.Length)]));
            string head = n % 9 == 0 ? $"§{n / 9 + 1}.{r.Next(1, 9)}  " : "";
            g.DrawString(head + words + ",", text, dark, area.X + 8, area.Y + 6 + line * 16.5f);
        }
        g.Restore(state);
        var bar = new RectangleF(area.Right - 14, area.Y + 1, 13, area.Height - 2);
        using (var track = new SolidBrush(Color.FromArgb(255, 232, 232, 232))) g.FillRectangle(track, bar);
        float thumbH = bar.Height / v.Target;
        using (var thumb = new SolidBrush(Color.FromArgb(255, 160, 160, 160)))
            g.FillRectangle(thumb, bar.X + 2, bar.Y + thumbH * v.Count, bar.Width - 4, thumbH);

        bool bottom = v.Count >= v.Target - 1;
        string hint = v.Text.Length > 0 ? v.Text : bottom ? "You reached the end. Press Y to accept." : "Press S to scroll down.";
        using (var hintBrush = new SolidBrush(v.Text.Length > 0 ? Bad : Color.FromArgb(255, 25, 25, 25)))
            g.DrawString(hint, button, hintBrush, new RectangleF(area.X, area.Bottom + 8, 380, 30), MiddleLeft);
        TimerBar(g, v, new RectangleF(area.X, box.Bottom - 22, 320, 8), Color.FromArgb(255, 0, 103, 192), Color.FromArgb(255, 220, 220, 220));

        var accept = new RectangleF(box.Right - 250, box.Bottom - 58, 112, 38);
        var decline = new RectangleF(box.Right - 128, box.Bottom - 58, 112, 38);
        using (var a = new SolidBrush(bottom ? Color.FromArgb(255, 0, 103, 192) : Color.FromArgb(255, 204, 204, 204))) g.FillRectangle(a, accept);
        using (var w = new SolidBrush(bottom ? Color.White : Color.FromArgb(255, 130, 130, 130)))
            g.DrawString("Accept (Y)", button, w, accept, Centered);
        using (var d = new SolidBrush(Color.FromArgb(255, 225, 225, 225))) g.FillRectangle(d, decline);
        g.DrawString("Decline", button, grey, decline, Centered);
    }

    /// <summary>Typing Test: the sentence in big monospace, typed letters bright, the rest dim.</summary>
    private static void Typing(Graphics g, QteView v)
    {
        if (!DarkPanel(g, v)) return;
        using var title = new Font("Segoe UI", 26, FontStyle.Bold, GraphicsUnit.Pixel);
        using var mono = new Font("Consolas", 46, FontStyle.Regular, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var paper = new SolidBrush(Paper);
        using var dim = new SolidBrush(Color.FromArgb(255, 95, 102, 118));
        using var caret = new SolidBrush(Warn);
        g.DrawString(v.Title, title, paper, new RectangleF(48, 30, 300, 44), MiddleLeft);

        // Monospace: every letter in its own cell, so typed and untyped line up.
        float cell = g.MeasureString("MM", mono).Width - g.MeasureString("M", mono).Width;
        float x0 = (Width - cell * v.Prompt.Length) / 2, y = 120;
        for (int i = 0; i < v.Prompt.Length; i++)
        {
            var ch = v.Prompt[i] == ' ' ? "·" : v.Prompt[i].ToString();
            g.DrawString(ch, mono, i < v.Typed.Length ? paper : dim, new RectangleF(x0 + i * cell, y, cell + 4, 70), Centered);
        }
        if (v.Typed.Length < v.Prompt.Length) g.FillRectangle(caret, x0 + v.Typed.Length * cell + 2, y + 62, cell - 4, 4);

        for (int i = 0; i < v.Target; i++)
        {
            using var mark = new SolidBrush(i < v.Count ? Bad : Color.FromArgb(70, 255, 255, 255));
            g.FillEllipse(mark, 50 + i * 34, 238, 22, 22);
        }
        g.DrawString("mistakes", small, dim, new RectangleF(50 + v.Target * 34 + 4, 230, 160, 38), MiddleLeft);
        TimerBar(g, v, new RectangleF(400, 244, 300, 10), Warn, Color.FromArgb(60, 255, 255, 255));
        g.DrawString($"{v.TimeLeft:0.0}s", small, paper, new RectangleF(400, 262, 200, 36), MiddleLeft);
    }

    /// <summary>Rhythm Bar: a long bar with a green zone and the sweeping marker; Space on green.</summary>
    private static void Rhythm(Graphics g, QteView v)
    {
        if (!DarkPanel(g, v)) return;
        using var title = new Font("Segoe UI", 34, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 22, FontStyle.Bold, GraphicsUnit.Pixel);
        using var key = new Font("Segoe UI", 20, FontStyle.Bold, GraphicsUnit.Pixel);
        using var paper = new SolidBrush(Paper);
        g.DrawString(v.Title, title, paper, new RectangleF(48, 28, 420, 56), MiddleLeft);
        for (int i = 0; i < v.Target; i++)
        {
            using var pip = new SolidBrush(i < v.Count ? Go : Color.FromArgb(80, 255, 255, 255));
            g.FillEllipse(pip, Width - 70 - (v.Target - i) * 36, 44, 24, 24);
        }

        var bar = new RectangleF(60, 130, Width - 120, 46);
        using (var track = Rounded(bar, 10))
        using (var b = new SolidBrush(Color.FromArgb(255, 34, 38, 52)))
            g.FillPath(b, track);
        var parts = v.Prompt.Split(',');
        if (parts.Length == 2 && int.TryParse(parts[0], out var start) && int.TryParse(parts[1], out var width))
            using (var zone = new SolidBrush(Go))
                g.FillRectangle(zone, bar.X + bar.Width * start / 100f, bar.Y + 4, bar.Width * width / 100f, bar.Height - 8);
        if (int.TryParse(v.Typed, out var pos))
        {
            float x = bar.X + bar.Width * pos / 100f;
            using var marker = new SolidBrush(Color.White);
            g.FillRectangle(marker, x - 4, bar.Y - 14, 8, bar.Height + 28);
        }

        var space = new RectangleF(Width / 2f - 90, 222, 180, 46);
        using (var face = Rounded(space, 10))
        using (var ring = new Pen(Paper, 3))
            g.DrawPath(ring, face);
        g.DrawString("SPACE", key, paper, space, Centered);
        using var dim = new SolidBrush(Dim);
        g.DrawString($"{v.TimeLeft:0.0}s", small, dim, new RectangleF(48, 228, 160, 40), MiddleLeft);
        g.DrawString("miss = disconnect", small, dim, new RectangleF(Width - 290, 228, 240, 40),
            new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center });
    }

    private static void Result(Graphics g, QteView v, RectangleF area, bool light = false)
    {
        bool passed = v.State == "passed";
        using var big = new Font("Segoe UI", 64, FontStyle.Bold, GraphicsUnit.Pixel);
        using var small = new Font("Segoe UI", 24, FontStyle.Bold, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(passed ? Go : Bad);
        using var sub = new SolidBrush(light ? Color.FromArgb(60, 64, 72) : Dim);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(passed ? "PASSED" : "FAILED", big, brush, new RectangleF(area.X, area.Y, area.Width, area.Height * 0.7f), center);
        g.DrawString(passed ? "you live to play another round" : "disconnecting…", small, sub,
            new RectangleF(area.X, area.Y + area.Height * 0.6f, area.Width, area.Height * 0.3f), center);
    }

    private static void WarningSign(Graphics g, PointF c, float r)
    {
        var pts = new[] { new PointF(c.X, c.Y - r), new PointF(c.X + r, c.Y + r * 0.8f), new PointF(c.X - r, c.Y + r * 0.8f) };
        using (var y = new SolidBrush(Color.FromArgb(255, 255, 210, 40))) g.FillPolygon(y, pts);
        using var f = new Font("Segoe UI", r * 1.2f, FontStyle.Bold, GraphicsUnit.Pixel);
        using var k = new SolidBrush(Color.Black);
        g.DrawString("!", f, k, new RectangleF(c.X - r, c.Y - r * 0.55f, 2 * r, 1.6f * r), new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
    }

    private static GraphicsPath Rounded(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
