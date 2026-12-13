using System.Drawing.Drawing2D;
using System.Reflection;
using CS2Chaos.Core;

namespace CS2Chaos;

/// <summary>Colors and fonts for the tray menu, one set per theme, matching the panel.</summary>
internal sealed record TrayPalette(
    Color Back, Color Hover, Color HoverText, Color Text, Color Dim, Color Rule, Color Accent, Color Danger,
    Color Border, string DisplayFont, FontStyle DisplayStyle, bool Caps)
{
    // Chaos: the overlay's violet ink, signal yellow and hot pink.
    public static readonly TrayPalette Chaos = new(
        Back: Color.FromArgb(23, 11, 42), Hover: Color.FromArgb(255, 230, 0), HoverText: Color.FromArgb(23, 11, 42),
        Text: Color.White, Dim: Color.FromArgb(185, 169, 214), Rule: Color.FromArgb(51, 32, 79),
        Accent: Color.FromArgb(255, 230, 0), Danger: Color.FromArgb(255, 61, 127), Border: Color.FromArgb(255, 230, 0),
        DisplayFont: "Bahnschrift SemiBold Condensed", DisplayStyle: FontStyle.Regular, Caps: false);

    // CS2 menu: dark slate, light caps, equip amber.
    public static readonly TrayPalette Cs2 = new(
        Back: Color.FromArgb(28, 30, 33), Hover: Color.FromArgb(58, 61, 66), HoverText: Color.White,
        Text: Color.FromArgb(232, 230, 225), Dim: Color.FromArgb(160, 157, 150), Rule: Color.FromArgb(60, 63, 68),
        Accent: Color.FromArgb(233, 182, 76), Danger: Color.FromArgb(232, 108, 96), Border: Color.FromArgb(70, 73, 78),
        DisplayFont: "Bahnschrift Light SemiCondensed", DisplayStyle: FontStyle.Regular, Caps: true);

    public static TrayPalette For(string theme) => Themes.Normalize(theme) == Themes.Cs2 ? Cs2 : Chaos;
}

/// <summary>
/// The tray icon's right-click menu, drawn in the app's theme: a title row, the everyday actions, a theme
/// switcher, panic, a quiet credit line and exit. Rebuilt colors on every open so a theme picked in the
/// panel shows up here too.
/// </summary>
internal static class TrayMenu
{
    public const string Author = "Arsynator";

    public static NotifyIcon Create(App app, Func<string> panelUrl, Func<string> overlayUrl, Action<string> openUrl)
    {
        var menu = new ContextMenuStrip { ShowImageMargin = false, ShowCheckMargin = false, Padding = new Padding(0, 4, 0, 4) };

        var title = new ToolStripLabel("CS2 Chaos") { Tag = Role.Title, Margin = new Padding(10, 6, 10, 4) };
        var open = new ToolStripMenuItem("Open control panel", null, (_, _) => openUrl(panelUrl())) { Tag = Role.Primary };
        var copy = new ToolStripMenuItem("Copy overlay address", null, (_, _) =>
        {
            try { Clipboard.SetText(overlayUrl()); }
            catch (Exception ex) { app.ReportError($"Clipboard: {ex.Message}"); }
        });

        var theme = new ToolStripMenuItem("Theme");
        foreach (var (id, name) in Themes.All)
        {
            var item = new ToolStripMenuItem(name) { Tag = id };
            item.Click += (_, _) =>
            {
                try { app.SetTheme(id); }
                catch (Exception ex) { app.ReportError($"Theme: {ex.Message}"); }
            };
            theme.DropDownItems.Add(item);
        }

        var panic = new ToolStripMenuItem("Panic: stop everything", null, (_, _) => app.Panic()) { Tag = Role.Danger };
        var exit = new ToolStripMenuItem("Exit", null, (_, _) =>
        {
            app.Shutdown();
            Application.Exit();
        });
        var credit = new ToolStripLabel($"Made by {Author}  v{Version()}") { Tag = Role.Credit, Margin = new Padding(10, 2, 10, 4) };

        menu.Items.AddRange(new ToolStripItem[]
        {
            title, open, copy, theme, new ToolStripSeparator(), panic, new ToolStripSeparator(), exit, credit,
        });

        menu.Opening += (_, _) => Apply(menu, theme, app.GetSettings().Theme);
        Apply(menu, theme, app.GetSettings().Theme);

        var tray = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "CS2 Chaos",
            ContextMenuStrip = menu,
        };
        tray.DoubleClick += (_, _) => openUrl(panelUrl());
        return tray;
    }

    private enum Role { Title, Primary, Danger, Credit }

    private static void Apply(ContextMenuStrip menu, ToolStripMenuItem themeItem, string themeId)
    {
        var p = TrayPalette.For(themeId);
        var renderer = new TrayRenderer(p);
        menu.Renderer = renderer;
        themeItem.DropDown.Renderer = renderer;
        menu.BackColor = p.Back;
        themeItem.DropDown.BackColor = p.Back;
        if (themeItem.DropDown is ToolStripDropDownMenu dd) { dd.ShowImageMargin = false; dd.ShowCheckMargin = true; }

        var body = new Font("Bahnschrift", 10f, FontStyle.Regular);
        foreach (ToolStripItem item in menu.Items) Style(item, p, body);
        foreach (ToolStripItem item in themeItem.DropDownItems)
        {
            Style(item, p, body);
            if (item is ToolStripMenuItem m) m.Checked = Equals(m.Tag, Themes.Normalize(themeId));
        }
    }

    private static void Style(ToolStripItem item, TrayPalette p, Font body)
    {
        item.ForeColor = p.Text;
        item.Font = body;
        item.Padding = new Padding(6, 5, 6, 5);
        switch (item.Tag)
        {
            case Role.Title:
                item.Font = new Font(p.DisplayFont, 15f, p.DisplayStyle);
                item.ForeColor = p.Accent;
                item.Text = p.Caps ? "CS2 CHAOS" : "CS2 Chaos";
                break;
            case Role.Primary:
                item.Font = new Font("Bahnschrift", 10f, FontStyle.Bold);
                break;
            case Role.Danger:
                item.ForeColor = p.Danger;
                break;
            case Role.Credit:
                item.Font = new Font("Bahnschrift", 8f, FontStyle.Regular);
                item.ForeColor = p.Dim;
                break;
        }
    }

    private static Icon LoadIcon()
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("CS2Chaos.app.ico");
            if (s is not null) return new Icon(s, SystemInformation.SmallIconSize);
        }
        catch (Exception) { /* fall back below */ }
        try { return Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? "") ?? SystemIcons.Application; }
        catch (Exception) { return SystemIcons.Application; }
    }

    public static string Version()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? "2" : $"{v.Major}.{v.Minor}";
    }
}

/// <summary>Flat, square, theme-colored menu drawing (no system gradients or rounded highlight).</summary>
internal sealed class TrayRenderer : ToolStripRenderer
{
    private readonly TrayPalette _p;
    public TrayRenderer(TrayPalette p) => _p = p;

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(_p.Back);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        using var pen = new Pen(_p.Border, 1);
        e.Graphics.DrawRectangle(pen, r);
        if (_p == TrayPalette.Chaos)
        {
            // the overlay's thick yellow frame, as a top band
            using var band = new SolidBrush(_p.Border);
            e.Graphics.FillRectangle(band, 0, 0, e.ToolStrip.Width, 3);
        }
        else
        {
            using var band = new SolidBrush(_p.Accent);
            e.Graphics.FillRectangle(band, 0, 0, e.ToolStrip.Width, 2);
        }
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var r = new Rectangle(2, 0, e.Item.Width - 4, e.Item.Height);
        using var b = new SolidBrush(_p.Hover);
        e.Graphics.FillRectangle(b, r);
        if (_p == TrayPalette.Cs2)
        {
            using var mark = new SolidBrush(_p.Accent);
            e.Graphics.FillRectangle(mark, 2, 0, 3, e.Item.Height);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var text = e.Text;
        if (_p.Caps && e.Item is ToolStripMenuItem) text = text?.ToUpperInvariant();
        var color = e.Item.Selected && e.Item.Enabled && e.Item is ToolStripMenuItem ? _p.HoverText : e.Item.ForeColor;
        TextRenderer.DrawText(e.Graphics, text, e.TextFont, e.TextRectangle, color,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int y = e.Item.Height / 2;
        using var pen = new Pen(_p.Rule, 1);
        e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var r = e.ArrowRectangle;
        int cx = r.Left + r.Width / 2, cy = r.Top + r.Height / 2;
        var pts = new[] { new Point(cx - 2, cy - 4), new Point(cx + 2, cy), new Point(cx - 2, cy + 4) };
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var b = new SolidBrush(e.Item?.Selected == true ? _p.HoverText : _p.Dim);
        e.Graphics.FillPolygon(b, pts);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var r = e.ImageRectangle;
        var box = new Rectangle(r.Left + 2, r.Top + (r.Height - 10) / 2, 10, 10);
        using var b = new SolidBrush(e.Item.Selected ? _p.HoverText : _p.Accent);
        e.Graphics.FillRectangle(b, box);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        using var b = new SolidBrush(_p.Back);
        e.Graphics.FillRectangle(b, e.AffectedBounds);
    }
}
