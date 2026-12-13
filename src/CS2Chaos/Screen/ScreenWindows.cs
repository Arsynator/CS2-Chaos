using System.Drawing;
using System.Runtime.InteropServices;
using CS2Chaos.Effects;
using CS2Chaos.Web;

namespace CS2Chaos.Screen;

/// <summary>
/// Shows the screen layers over CS2: one click-through, never-focused, topmost window per layer, covering the CS2
/// window. A layer is drawn once (and again when its picture or the CS2 window size changes); after that only its
/// opacity is updated, which costs next to nothing. Runs on the UI thread from a 30 fps WinForms timer, and hides
/// everything while CS2 is not the foreground window. Works with CS2 in windowed or borderless mode; exclusive
/// fullscreen would minimise the game when a window appears over it.
/// </summary>
public sealed class ScreenWindows : IDisposable
{
    private readonly Func<IReadOnlyList<ScreenDto>> _layers;
    private readonly Func<QteView?> _qte;
    private readonly Media.AdPlayer? _ads;
    private readonly Action<string> _error;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 33 };
    private readonly Dictionary<string, LayerWindow> _windows = new();
    private LayerWindow? _qteWindow, _adWindow;
    private bool _failed;

    public ScreenWindows(Func<IReadOnlyList<ScreenDto>> layers, Action<string> error, Func<QteView?>? qte = null,
        Media.AdPlayer? ads = null)
    {
        _layers = layers;
        _qte = qte ?? (() => null);
        _ads = ads;
        _error = error;
        _timer.Tick += (_, _) => Update();
        _timer.Start();
    }

    private void Update()
    {
        if (_failed) return;
        try
        {
            var layers = _layers();
            var qte = _qte();
            var ad = _ads?.View();
            var target = layers.Count > 0 || qte is not null || ad is not null ? Cs2Window() : null;
            if (target is null)
            {
                foreach (var w in _windows.Values) w.Hide();
                _qteWindow?.Hide();
                _adWindow?.Hide();
                if (layers.Count == 0) CloseAll();
                if (qte is null) CloseQte();
                if (ad is null) CloseAd();
                return;
            }
            var bounds = target.Value;
            UpdateQte(qte, bounds);
            UpdateAd(ad, bounds);
            var keep = new HashSet<string>(layers.Select(l => l.Id)); // one window per effect: a new step redraws it in place
            foreach (var key in _windows.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                _windows[key].Dispose();
                _windows.Remove(key);
            }
            foreach (var l in layers) // oldest first: each newer window is raised above the older ones
            {
                if (!_windows.TryGetValue(l.Id, out var w)) _windows[l.Id] = w = new LayerWindow();
                w.Show(l, bounds, ScreenLook.Alpha(l.KindValue, l.Elapsed));
            }
            _adWindow?.Raise();  // the ad above the screen effects
            _qteWindow?.Raise(); // and the quick-time event above everything
        }
        catch (Exception ex)
        {
            _failed = true; // never spam errors 30 times a second: screen effects just stop drawing over the game
            CloseAll();
            _error($"Screen effects can't draw over the game: {ex.Message}");
        }
    }

    private void CloseAll()
    {
        foreach (var w in _windows.Values) w.Dispose();
        _windows.Clear();
        CloseQte();
        CloseAd();
    }

    private void CloseQte()
    {
        _qteWindow?.Dispose();
        _qteWindow = null;
    }

    private void CloseAd()
    {
        _adWindow?.Dispose();
        _adWindow = null;
    }

    /// <summary>Ad Break: the video in a 16:9 box in the middle of the game window (1080p = 1216 × 684).</summary>
    private void UpdateAd(AdView? ad, Rectangle game)
    {
        if (ad is null || _ads is null) { CloseAd(); return; }
        double s = game.Height / 1080.0;
        int w = (int)Math.Round(AdPainter.Width * s), h = (int)Math.Round(AdPainter.Height * s);
        var rect = new Rectangle(game.Left + (game.Width - w) / 2, game.Top + (game.Height - h) / 2, w, h);
        _adWindow ??= new LayerWindow();
        var key = $"{ad.Serial}|{ad.Frame}|{ad.SkipIn}|{(int)ad.Elapsed}";
        _adWindow.ShowPicture(key, rect, 1, (pw, ph) =>
        {
            Bitmap? pic = null;
            _ads.WithFrame((frame, view) => pic = AdPainter.Paint(frame, view, pw, ph));
            return pic ?? new Bitmap(Math.Max(1, pw), Math.Max(1, ph));
        });
    }

    /// <summary>The quick-time event: a panel in the middle of the game window, sized to it (1080p = 760 × 340).</summary>
    private void UpdateQte(QteView? qte, Rectangle game)
    {
        if (qte is null) { CloseQte(); return; }
        double s = game.Height / 1080.0;
        int w = (int)Math.Round(QtePainter.Width * s), h = (int)Math.Round(QtePainter.Height * s);
        var rect = new Rectangle(game.Left + (game.Width - w) / 2, game.Top + (int)(game.Height * 0.56) - h / 2, w, h);
        _qteWindow ??= new LayerWindow();
        _qteWindow.ShowPicture(qte.Key, rect, 1, (pw, ph) => QtePainter.Paint(qte, pw, ph));
    }

    /// <summary>The CS2 window's screen rectangle in pixels when CS2 is in front, else null.</summary>
    private static Rectangle? Cs2Window()
    {
        if (!Input.Foreground.IsCs2Foreground()) return null;
        var hwnd = GetForegroundWindow();
        if (hwnd == 0 || !GetWindowRect(hwnd, out var r)) return null;
        var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        return rect.Width > 0 && rect.Height > 0 ? rect : null;
    }

    public void Dispose()
    {
        _timer.Dispose();
        CloseAll();
    }

    private sealed class LayerWindow : Form
    {
        private const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80,
            WS_EX_NOACTIVATE = 0x8000000, WS_EX_TOPMOST = 0x8;
        private string? _drawnKey;
        private Rectangle _drawnBounds;
        private byte _alpha = 255;
        private bool _hasContent;

        public LayerWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST;
                return cp;
            }
        }

        public void Show(ScreenDto layer, Rectangle bounds, double alpha) =>
            ShowPicture(layer.Key, bounds, alpha, (w, h) => ScreenPainter.Paint(layer.KindValue, layer.Seed, layer.Step, w, h));

        /// <summary>Shows the picture <paramref name="paint"/> makes; it is only painted again when the key or bounds change.</summary>
        public void ShowPicture(string key, Rectangle bounds, double alpha, Func<int, int, Bitmap> paint)
        {
            var a = (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1));
            if (!Visible)
            {
                Bounds = bounds;
                Show(); // ShowWithoutActivation: never takes focus from the game
            }
            if (_drawnKey != key || _drawnBounds != bounds)
            {
                using var bmp = paint(bounds.Width, bounds.Height);
                SetContent(bmp, bounds, a);
                _drawnKey = key;
                _drawnBounds = bounds;
                _alpha = a;
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            else if (a != _alpha)
            {
                SetAlpha(a);
                _alpha = a;
            }
        }

        public void Raise()
        {
            if (Visible) SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        /// <summary>Uploads the picture (straight alpha; GetHbitmap premultiplies it) with an overall opacity.</summary>
        private void SetContent(Bitmap bmp, Rectangle bounds, byte alpha)
        {
            var screen = GetDC(0);
            var mem = CreateCompatibleDC(screen);
            var hbmp = bmp.GetHbitmap(Color.FromArgb(0));
            var old = SelectObject(mem, hbmp);
            try
            {
                var size = new SIZE(bmp.Width, bmp.Height);
                var src = new POINT(0, 0);
                var dst = new POINT(bounds.Left, bounds.Top);
                var blend = Blend(alpha);
                if (!UpdateLayeredWindow(Handle, screen, ref dst, ref size, mem, ref src, 0, ref blend, ULW_ALPHA))
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                _hasContent = true;
            }
            finally
            {
                SelectObject(mem, old);
                DeleteObject(hbmp);
                DeleteDC(mem);
                ReleaseDC(0, screen);
            }
        }

        /// <summary>Changes only the opacity: no picture is sent again.</summary>
        private void SetAlpha(byte alpha)
        {
            if (!_hasContent) return;
            var blend = Blend(alpha);
            UpdateLayeredWindow(Handle, 0, 0, 0, 0, 0, 0, ref blend, ULW_ALPHA);
        }

        private static BLENDFUNCTION Blend(byte alpha) =>
            new() { BlendOp = 0 /* AC_SRC_OVER */, BlendFlags = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
    }

    private const int ULW_ALPHA = 2;
    private const uint SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10;
    private static readonly nint HWND_TOPMOST = -1;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int Cx, Cy; public SIZE(int cx, int cy) { Cx = cx; Cy = cy; } }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, ref POINT pptDst, ref SIZE psize, nint hdcSrc,
        ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    /// <summary>The same call with no position, size or picture: only the blend (opacity) changes.</summary>
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(nint hwnd, nint hdcDst, nint pptDst, nint psize, nint hdcSrc,
        nint pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
}
