using System.ComponentModel;
using System.Diagnostics;
using System.Runtime;
using System.Text.Json;
using CS2Chaos.Audio;
using CS2Chaos.Input;

namespace CS2Chaos;

internal static class Program
{
    private const string MutexName = "CS2Chaos.SingleInstance";

    [STAThread]
    private static void Main()
    {
        // Must run first: applies <ApplicationHighDpiMode>PerMonitorV2 (needed for correct mouse deltas).
        ApplicationConfiguration.Initialize();
        // Avoid long blocking gen-2 collections: a GC pause stalls the hook callbacks, and Windows removes a
        // low-level hook that answers too slowly.
        GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;

        var baseDir = AppContext.BaseDirectory;
        using var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        if (!createdNew)
        {
            // Already running: just bring up its panel.
            OpenUrl($"http://127.0.0.1:{ReadPort(baseDir)}/panel.html");
            return;
        }

        App? app = null;
        var injector = new SendInputInjector();
        var mute = new Cs2SessionMute();
        var sounds = new SoundPlayer(
            Path.Combine(baseDir, "sounds"),
            () => app?.GetSettings().SoundDeviceId,
            () => app?.GetSettings().SoundVolume ?? 0.8f);
        var mouse = new HookedMouse();
        app = new App(baseDir, injector, mute, sounds, Foreground.IsCs2Foreground, () => DateTime.UtcNow,
            mouse: mouse);

        // Cleanup on every way out. Shutdown is idempotent.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => app.ReportError($"UI error: {e.Exception.Message}");
        Application.ApplicationExit += (_, _) => app.Shutdown();
        AppDomain.CurrentDomain.ProcessExit += (_, _) => app.Shutdown();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => app.Shutdown();

        var hooks = new InputHooks(app.Filter);
        hooks.PanicPressed += app.Panic;
        hooks.ShieldPressed += () => app.UseShield();
        app.HooksActive = () => hooks.Active;
        // Disposal order: hooks off first, then the injector drains its queue (incl. the panic ReleaseAll).
        app.Own(hooks);
        app.Own(mouse);
        app.Own(injector);
        try { hooks.Start(); }
        catch (Win32Exception ex) { app.ReportError($"Input hooks failed: {ex.Message}"); }

        string? webError = null;
        try
        {
            // Started from the thread pool: no UI synchronization context exists yet, but stay safe.
            Task.Run(() => app.StartWebAsync(Path.Combine(baseDir, "wwwroot"))).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            webError = $"Web server failed to start on port {app.GetSettings().Port}: {ex.Message}";
            app.ReportError(webError);
        }

        app.StartTwitch();
        app.StartTimer();

        string PanelUrl() => app.WebPort != 0 ? app.PanelUrl : $"http://127.0.0.1:{app.GetSettings().Port}/panel.html";
        string OverlayUrl() => app.WebPort != 0 ? app.OverlayUrl : $"http://127.0.0.1:{app.GetSettings().Port}/overlay.html";

        using var tray = TrayMenu.Create(app, PanelUrl, OverlayUrl, OpenUrl);
        tray.Visible = true;
        if (webError is not null)
            tray.ShowBalloonTip(10000, "CS2 Chaos", webError, ToolTipIcon.Error);
        else
            tray.ShowBalloonTip(5000, "CS2 Chaos", $"Running. Control panel: {PanelUrl()}", ToolTipIcon.Info);

        if (app.FirstRun && webError is null) OpenUrl(PanelUrl());

        // Screen effects are drawn over the game from the UI thread (window handles belong to it).
        using var screen = new CS2Chaos.Screen.ScreenWindows(app.ScreenLayers, app.ReportError, app.QteNow, app.Ads);

        Application.Run();

        app.Shutdown();
        tray.Visible = false;
        GC.KeepAlive(mutex);
    }

    private static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose(); }
        catch (Exception) { /* no default browser: the URL is in the tray balloon */ }
    }

    /// <summary>Reads only the port from settings.json without touching the file (the running instance owns it).</summary>
    private static int ReadPort(string baseDir)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(baseDir, "settings.json")));
            if (doc.RootElement.TryGetProperty("port", out var p) && p.TryGetInt32(out var port) && port is >= 1024 and <= 65535)
                return port;
        }
        catch (Exception) { }
        return 8787;
    }
}
