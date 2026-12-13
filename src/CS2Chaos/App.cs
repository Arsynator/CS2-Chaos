using System.Diagnostics;
using System.Text.Json;
using CS2Chaos.Audio;
using CS2Chaos.Binds;
using CS2Chaos.Console;
using CS2Chaos.Core;
using CS2Chaos.Effects;
using CS2Chaos.Gsi;
using CS2Chaos.Input;
using CS2Chaos.Twitch;
using CS2Chaos.Voting;
using CS2Chaos.Web;
using Microsoft.AspNetCore.Builder;

namespace CS2Chaos;

/// <summary>
/// Composes every service into the running app and implements the control surface the web server exposes.
/// UI-free so it can be tested: Program adds the hooks, tray and process-exit wiring.
/// Never logs to disk; errors surface as <see cref="StatusDto.LastError"/>.
/// </summary>
public sealed class App : IAppControl, IDisposable
{
    public const string DefaultPanicKey = "Ctrl+Alt+End";
    public const string DefaultCommandKey = "F13";
    private const string TestOwner = GameConsole.SetupTestOwner;
    private static readonly TimeSpan TestDuration = TimeSpan.FromSeconds(2);
    /// <summary>A queued test that never reached CS2 (not in front, chat open) is taken back after this long.</summary>
    private static readonly TimeSpan TestGiveUp = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan BindRetryInterval = TimeSpan.FromSeconds(10);

    private readonly string _settingsPath;
    private readonly IInjector _injector;
    private readonly IGameMute _mute;
    private readonly ISoundPlayer _sounds;
    private readonly Func<bool> _cs2Foreground;
    private readonly Func<DateTime> _utcNow;
    private CaseHud _caseHud = null!;
    private ScreenHud _screenHud = null!;
    private readonly QteHud _qteHud = new();
    private readonly VoteModifiers _votes = new();
    private readonly DisconnectGuard _guard;
    private readonly string _baseDir;

    /// <summary>Ad Break's video player (Program draws it over the game).</summary>
    public Media.AdPlayer Ads { get; }
    private readonly EffectCatalog _catalog;
    private readonly EffectContext _ctx;
    private readonly EffectEngine _engine;
    private readonly VoteManager _vote;
    private readonly GameConsole _console;
    private readonly RestoreJournal _journal;
    private readonly Func<string?> _findCs2Dir;
    /// <summary>Held mouse buttons, for the re-press after a console release (null: mouse buttons are not re-pressed).</summary>
    private readonly IPhysicalMouse? _mouse;

    private readonly object _settingsLock = new();
    private readonly object _bindLock = new();
    private readonly object _twitchLock = new();
    private readonly List<IDisposable> _owned = new();

    private volatile AppSettings _settings;
    private volatile GameState _game = GameState.Unknown;
    private volatile string? _lastError;

    private volatile BindWatcher? _watcher;
    private volatile string? _bindPath;
    private TimeSpan _sinceBindRetry;

    // Console setup state. _cfgDir: <cs2>\game\csgo\cfg once known (the console reads it live).
    private volatile string? _cfgDir;
    private volatile bool _installed;
    private readonly object _testLock = new();
    private DateTime? _testStarted;   // setup test queued, not yet sent
    private DateTime? _testRestoreAt; // setup test sent; restore due then
    private volatile bool _testSent;  // a setup test's lines reached CS2 since the key was last changed

    private TwitchChatClient? _twitch;
    private CancellationTokenSource? _twitchCts;
    private string _twitchChannel = "";
    private bool _twitchEnabled;

    private WebApplication? _web;
    private System.Threading.Timer? _timer;
    private readonly Stopwatch _tickClock = new();
    private int _ticking;
    private bool? _lastForeground;
    private int _shutdown;

    /// <param name="findCs2InstallDir">Where CS2 is installed (null = not found); defaults to the Steam lookup. Tests inject a temp dir.</param>
    public App(string baseDir, IInjector injector, IGameMute mute, ISoundPlayer sounds,
        Func<bool> cs2Foreground, Func<DateTime> utcNow, Func<string?>? findCs2InstallDir = null, IPhysicalMouse? mouse = null)
    {
        _mouse = mouse;
        _settingsPath = Path.Combine(baseDir, "settings.json");
        _injector = injector;
        _mute = mute;
        _sounds = sounds;
        _cs2Foreground = cs2Foreground;
        _utcNow = utcNow;
        _findCs2Dir = findCs2InstallDir ?? FindCs2Dir;

        _baseDir = baseDir;
        _settings = LoadSettings();
        Filter = new InputFilter(ParsePanicOrDefault(_settings.PanicKey));
        Filter.SetShieldChord(ParseShieldOrNull(_settings.ShieldKey));
        Ads = new Media.AdPlayer(AdFolder, () => _settings.SoundDeviceId, () => _settings.SoundVolume, msg => _lastError = msg);
        _owned.Add(Ads);
        var journal = _journal = new RestoreJournal(Path.Combine(baseDir, "restore-journal.json"));
        _console = NewConsole(journal);

        _catalog = new EffectCatalog(InputEffects.All().Concat(AudioEffects.All()));
        var director = new ChaosDirector(_catalog, () => _settings, GatedAllowed, Duration, new Random());
        _screenHud = new ScreenHud(utcNow);
        _guard = new DisconnectGuard(() => _game, () => _settings.MaxDisconnectsPerMatch, _screenHud);
        _ctx = new EffectContext
        {
            Binds = () => _watcher?.Current ?? BindMap.Empty,
            Filter = Filter,
            Injector = injector,
            Game = () => _game,
            Sounds = sounds,
            Mute = mute,
            Rng = new Random(),
            Console = _console,
            InputTargetFocused = Cs2ForegroundSafe,
            Case = _caseHud = new CaseHud(utcNow),
            Screen = _screenHud,
            Qte = _qteHud,
            Guard = _guard,
            Ads = Ads,
            Votes = _votes,
            MouseDown = k => _mouse?.IsDown(k) ?? false,
            Director = director,
        };
        _engine = new EffectEngine(_catalog, _ctx, InputGateOpen, utcNow);
        director.Attach(_engine, _ctx);
        _engine.Error += msg => _lastError = msg;
        _vote = new VoteManager(_catalog, _engine, _ctx, () => _settings, GatedAllowed, new Random());

        WatchBinds();

        // Crash recovery: whatever an earlier run left changed is put back (it is sent once CS2 can take it).
        if (journal.LoadError is not null) _lastError = $"Restore journal unreadable, effects that change CS2 settings are off: {journal.LoadError}";
        Safe(_console.RestoreAll);
    }

    private GameConsole NewConsole(RestoreJournal journal)
    {
        var cs2 = SafeFindCs2Dir();
        var cfg = cs2 is null ? null : Path.Combine(cs2, "game", "csgo", "cfg");
        _cfgDir = cfg is not null && Directory.Exists(cfg) ? cfg : null;
        _installed = _cfgDir is not null && File.Exists(CmdFilePath(_cfgDir));

        var cvarSnapshot = new CvarSnapshot(ConvarFiles);
        // Older versions guessed cl_crosshaircolor "1" when the vcfg didn't hold it and journaled that guess as the
        // original, which turned r/g/b-coloured crosshairs green on every restore. While the vcfg still doesn't hold
        // it, forget it: with no known original the app never changes it again.
        if (cvarSnapshot.Get("cl_crosshaircolor") is null) journal.ForgetBaselineCvar("cl_crosshaircolor");
        var console = new GameConsole(() => _cfgDir, () => ParseCommandKey(_settings.CommandKey), () => _settings.CommandKeyConfirmed,
            _injector, CanSendCommands, () => _watcher?.Current ?? BindMap.Empty, cvarSnapshot, journal, _utcNow,
            Activity);
        // A console "-action" releases it for every key: re-press the ones the streamer is still holding.
        console.RestoreLinesSent = lines =>
        {
            try
            {
                HeldKeyRepress.OnRestoreLinesSent(lines, _watcher?.Current ?? BindMap.Empty, Filter, _injector, Cs2ForegroundSafe,
                    _mouse, console.BindOverridden);
            }
            catch (Exception ex) { _lastError = ex.Message; }
        };
        return console;
    }

    /// <summary>The console channel, for tests and diagnostics.</summary>
    public IGameConsole CommandChannel => _console;

    private string? SafeFindCs2Dir()
    {
        try { return _findCs2Dir(); }
        catch (Exception ex)
        {
            _lastError = $"CS2 install folder search failed: {ex.Message}";
            return null;
        }
    }

    private static string? FindCs2Dir() => Cs2Paths.FindSteamPath() is { } steam ? Cs2Paths.FindCs2InstallDir(steam) : null;

    private static string CmdFilePath(string cfgDir) => Path.Combine(cfgDir, ConsoleSetup.Folder, ConsoleSetup.File);

    /// <summary>The user's convars first (they win on duplicates), then the machine's; both next to the bind file.</summary>
    private IEnumerable<string> ConvarFiles()
    {
        var dir = _bindPath is { } p ? Path.GetDirectoryName(p) : null;
        if (dir is null) return Array.Empty<string>();
        return new[] { Path.Combine(dir, "cs2_user_convars_0_slot0.vcfg"), Path.Combine(dir, "cs2_machine_convars.vcfg") };
    }

    public const string CommandKeyRangeMessage =
        "Pick a key from F13 to F24; they don't exist on normal keyboards, so they never clash with your binds.";

    private static readonly HashSet<InputKey> CommandKeys =
        Enumerable.Range(13, 12).Select(n => KeyNames.FromCs2("F" + n)!.Value).ToHashSet();

    /// <summary>
    /// F13–F24 only (the injector taps it): no physical key collides with them and a real key press can't re-run
    /// cmd.cfg. Null for anything else, including an older settings file's key, which then counts as not set up.
    /// </summary>
    private static InputKey? ParseCommandKey(string? name)
    {
        var k = string.IsNullOrWhiteSpace(name) ? null : KeyNames.FromCs2(name.Trim());
        return k is { } key && CommandKeys.Contains(key) ? key : null;
    }

    /// <summary>
    /// Command-key presses go to CS2 only while it is in front and the streamer is not typing in chat. Menus are fine
    /// (binds fire there, so restores can flush). With no GSI the activity is unknown, so it only needs focus.
    /// </summary>
    private bool CanSendCommands()
    {
        try
        {
            if (!_cs2Foreground()) return false;
            var g = _game;
            return !GameGate.GsiConnected(g, _utcNow()) || g.Activity != "textinput";
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return false;
        }
    }

    /// <summary>GSI's activity for the console: a restore is only finished after a send while playing (unknown without GSI).</summary>
    private GameActivity Activity()
    {
        try
        {
            var g = _game;
            if (!GameGate.GsiConnected(g, _utcNow())) return GameActivity.Unknown;
            return g.Activity == "playing" ? GameActivity.Playing : GameActivity.NotPlaying;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return GameActivity.NotPlaying; // can't tell: don't finish restores on this send
        }
    }

    /// <summary>The filter the input hooks must use (Program creates the hooks from it).</summary>
    public InputFilter Filter { get; }

    /// <summary>Set by Program once the hooks exist.</summary>
    public Func<bool> HooksActive { get; set; } = () => false;

    /// <summary>True when there was no settings.json at startup (defaults were written).</summary>
    public bool FirstRun { get; private set; }

    /// <summary>Port the web server was started on (settings changes apply after a restart).</summary>
    public int WebPort { get; private set; }

    public string PanelUrl => $"http://127.0.0.1:{WebPort}/panel.html";
    public string OverlayUrl => $"http://127.0.0.1:{WebPort}/overlay.html";

    /// <summary>Creates the chat client for a channel; replaceable for tests.</summary>
    public Func<string, TwitchChatClient> TwitchFactory { get; set; } = ch => new TwitchChatClient(ch);

    // ───────────────────────── startup (called by Program) ─────────────────────────

    public async Task StartWebAsync(string webRoot)
    {
        var port = _settings.Port;
        var web = WebApp.Build(this, port, webRoot);
        await web.StartAsync().ConfigureAwait(false);
        _web = web;
        WebPort = port;
    }

    /// <summary>Connects to the configured channel (if any) and follows channel changes from then on.</summary>
    public void StartTwitch()
    {
        lock (_twitchLock)
        {
            _twitchEnabled = true;
            RestartTwitchLocked(_settings.Channel);
        }
    }

    /// <summary>Starts the 50 ms tick timer.</summary>
    public void StartTimer()
    {
        _tickClock.Restart();
        _timer = new System.Threading.Timer(_ => TimerTick(), null, 50, 50);
    }

    /// <summary>Disposed by <see cref="Shutdown"/> in the order added (after effects are stopped and keys released).</summary>
    public void Own(IDisposable d)
    {
        lock (_owned) _owned.Add(d);
    }

    public void ReportError(string message) => _lastError = message;

    // ───────────────────────── ticking ─────────────────────────

    private void TimerTick() => TickCore(null);

    /// <summary>One app step. Never throws; skipped if the previous tick is still running.</summary>
    public void Tick(TimeSpan dt) => TickCore(dt);

    /// <param name="fixedDt">The step to use; null = measure the time since the last tick that ran (timer).</param>
    private void TickCore(TimeSpan? fixedDt)
    {
        if (Volatile.Read(ref _shutdown) != 0) return;
        if (Interlocked.Exchange(ref _ticking, 1) != 0) return;
        try
        {
            // Re-checked inside the guard: Shutdown sets the flag, then waits for a tick that already got in.
            if (Volatile.Read(ref _shutdown) != 0) return;

            // Measured inside the guard, so the time of a skipped (overlapping) tick is carried into this one.
            TimeSpan dt;
            if (fixedDt is { } f) dt = f;
            else
            {
                dt = _tickClock.Elapsed;
                _tickClock.Restart();
                // A long stall (debugger, sleep) must not burn a whole effect in one step.
                if (dt > TimeSpan.FromSeconds(1)) dt = TimeSpan.FromSeconds(1);
            }

            Safe(CheckForeground);
            Safe(() => RetryBinds(dt));
            Safe(() => _engine.Tick(dt));
            Safe(() => _vote.Tick(dt));
            Safe(() => _guard.Tick(dt));
            Safe(TickConsole);
        }
        finally
        {
            Volatile.Write(ref _ticking, 0);
        }
    }

    private void Safe(Action a)
    {
        try { a(); }
        catch (Exception ex) { _lastError = ex.Message; }
    }

    /// <summary>Lets the console write and press, and ends the setup test when due.</summary>
    private void TickConsole()
    {
        bool restoreTest = false;
        lock (_testLock)
        {
            if (_testStarted is { } started && _utcNow() - started > TestGiveUp) { _testStarted = null; restoreTest = true; }
            if (_testRestoreAt is { } at && _utcNow() >= at) { _testRestoreAt = null; restoreTest = true; }
        }
        if (restoreTest) _console.Restore(TestOwner);
        _console.Tick();
        lock (_testLock)
        {
            // The 2 s count from the moment the lines went out (the streamer may still be switching to CS2).
            if (_testStarted is not null && !_console.SetupTestPending)
            {
                _testStarted = null;
                _testRestoreAt = _utcNow() + TestDuration;
                _testSent = true;
            }
        }
    }

    private void CheckForeground()
    {
        var fg = _cs2Foreground();
        // Key-ups can be lost while CS2 is in the background (secure desktop, elevated windows):
        // forget held keys on regaining focus so effects never re-press a stale key.
        if (fg && _lastForeground == false) Filter.ClearPhysical();
        _lastForeground = fg;
    }

    private void RetryBinds(TimeSpan dt)
    {
        _sinceBindRetry += dt;
        if (_sinceBindRetry < BindRetryInterval) return;
        _sinceBindRetry = TimeSpan.Zero;
        var w = _watcher;
        // Retry only while nothing was ever loaded; a watcher that loaded once keeps its last good map.
        if (w is null || ReferenceEquals(w.Current, BindMap.Empty)) WatchBinds();
    }

    private bool InputGateOpen(EffectPhase phase)
    {
        try
        {
            // Without the hooks there is no panic hotkey (and blocks could not work): no input effect may run.
            if (!HooksActiveSafe()) return false;
            return GameGate.InputEffectsMayRun(_game, _cs2Foreground(), _settings.WaitUntilAlive, _utcNow(), phase);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return false;
        }
    }

    private bool Cs2ForegroundSafe()
    {
        try { return _cs2Foreground(); }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return false;
        }
    }

    private bool HooksActiveSafe()
    {
        try { return HooksActive(); }
        catch (Exception) { return false; }
    }

    /// <summary>Gated (input) effects may be fired or put up for a vote: GSI is connected and the hooks are installed.</summary>
    private bool GatedAllowed() => GsiConnectedSafe() && HooksActiveSafe();

    private bool GsiConnectedSafe()
    {
        try { return GameGate.GsiConnected(_game, _utcNow()); }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return false;
        }
    }

    // ───────────────────────── IAppControl ─────────────────────────

    public StateDto GetState()
    {
        var settings = _settings;
        var gsi = GsiConnectedSafe();
        bool fg;
        try { fg = _cs2Foreground(); } catch (Exception) { fg = false; }
        bool hooks = HooksActiveSafe();

        var w = _watcher;
        string? bindError = _bindPath is null ? "CS2 bind file not found (is Steam installed? set a bind file override)" : w?.LastError;

        var status = new StatusDto(
            TwitchConnected: _twitch?.Connected ?? false,
            GsiConnected: gsi,
            HooksActive: hooks,
            Cs2Foreground: fg,
            BindFile: _bindPath,
            BindError: bindError,
            SoundWarning: (_sounds as SoundPlayer)?.LastWarning,
            LastError: _lastError,
            CommandKeyReady: _console.Ready,
            PendingCommands: _console.OutstandingCount,
            CommandKeyLine: ParseCommandKey(settings.CommandKey) is null ? null : ConsoleSetup.ConsoleLine(settings.CommandKey.Trim()),
            CommandKeyInstalled: _installed,
            CommandKeyConfirmed: settings.CommandKeyConfirmed,
            CommandKeyReason: _console.UnavailableReason,
            CommandKeyTested: _testSent,
            Theme: settings.Theme,
            OverlayTheme: settings.OverlayTheme,
            OverlayScale: settings.OverlayScale);

        var effects = _catalog.All.Where(fx => !fx.Hidden).Select(fx =>
        {
            settings.Effects.TryGetValue(fx.Id, out var s);
            string? reason;
            if (fx.Category.IsGated() && !gsi) reason = "GSI not connected";
            else if (fx.Category.IsGated() && !hooks) reason = "input hooks not active";
            else
            {
                try { reason = fx.WhyUnavailable(_ctx); }
                catch (Exception ex) { reason = ex.Message; }
            }
            return new EffectInfoDto(fx.Id, fx.Name, fx.Category.ToString(), s?.Enabled ?? fx.EnabledByDefault,
                Duration(fx, settings).TotalSeconds, reason);
        }).ToList();

        return new StateDto(_vote.Snapshot(), _engine.Snapshot(), status, effects, _caseHud.Snapshot(),
            settings.ScreenOnOverlay ? _screenHud.Snapshot() : Array.Empty<ScreenDto>(), _qteHud.Snapshot())
        {
            Ad = Ads.View(),
            Shields = _votes.Shields,
            ShieldKey = ParseShieldOrNull(settings.ShieldKey) is not null ? settings.ShieldKey : null,
        };
    }

    /// <summary>The screen layers to draw over the game now (whatever the overlay setting).</summary>
    public IReadOnlyList<ScreenDto> ScreenLayers() => _screenHud.Snapshot();

    /// <summary>The quick-time event to draw over the game now, if any.</summary>
    public QteView? QteNow() => _qteHud.Snapshot();

    public void StartVoting() => _vote.Start();
    public void PauseVoting() => _vote.Pause();
    public void SkipRound() => _vote.Skip();

    public ActivationResult Fire(string id)
    {
        var fx = _catalog.Get(id);
        if (fx is null) return ActivationResult.UnknownId;
        // Without GSI or hooks the gate can never open: say so instead of queueing forever.
        if (fx.Category.IsGated() && !GatedAllowed()) return ActivationResult.Unavailable;
        return _engine.Activate(id, Duration(fx, _settings), fromVote: false);
    }

    /// <summary>Zero for one-shots (configured durations never apply to them); else the configured or default duration.</summary>
    private static TimeSpan Duration(IEffect fx, AppSettings settings)
    {
        if (fx.DefaultDuration == TimeSpan.Zero) return TimeSpan.Zero;
        return settings.Effects.TryGetValue(fx.Id, out var s) && s.DurationSeconds is { } d
            ? TimeSpan.FromSeconds(d)
            : fx.DefaultDuration;
    }

    /// <summary>The panel's "Stop everything": stops effects, releases injected keys and restores every console change (as Panic does).</summary>
    public void StopAll()
    {
        Safe(_votes.ClearPending);
        Safe(_engine.StopAll);
        Safe(Ads.Stop);
        Safe(_injector.ReleaseAll); // belt and braces: an effect whose Stop threw may still hold a key
        Safe(_console.RestoreAll);  // and whatever an effect's Stop could not restore
    }

    public AppSettings GetSettings() => _settings;

    public void SaveSettings(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        lock (_settingsLock)
        {
            var next = Clamp(Clone(s));
            var chord = PanicChord.Parse(next.PanicKey); // throws before anything is saved
            PanicChord? shield = null;
            if (next.ShieldKey is { Length: > 0 } sk)
            {
                try { shield = PanicChord.Parse(sk); }
                catch (FormatException ex) { throw new UserInputException($"Shield key: {ex.Message}"); }
                if (shield == chord) throw new UserInputException("The shield key can't be the panic key.");
            }
            var old = _settings;
            bool keyChanged = !string.Equals(old.CommandKey, next.CommandKey, StringComparison.OrdinalIgnoreCase);
            // An unchanged key is only checked against the panic key: a key saved by an older version outside
            // F13–F24 must not block every other settings save (it just counts as "not set up").
            var cmdKey = ParseCommandKey(next.CommandKey);
            if (cmdKey is null && keyChanged) throw new UserInputException(CommandKeyRangeMessage);
            if (cmdKey is { } ck && ck == chord.Key)
                throw new UserInputException($"{next.CommandKey} is the panic key; use a different command key or panic key.");
            if (keyChanged && cmdKey is { } changedKey)
            {
                CheckKeyChangeAllowed(changedKey, next.CommandKey);
                CheckKeyUnbound(changedKey, next.CommandKey);
            }
            // Only the confirm endpoint confirms, and a different key has to be bound and tested again.
            next.CommandKeyConfirmed = old.CommandKeyConfirmed &&
                string.Equals(old.CommandKey, next.CommandKey, StringComparison.OrdinalIgnoreCase);
            SettingsStore.Save(_settingsPath, next);

            _settings = next;
            if (keyChanged) _testSent = false;
            Filter.SetPanicChord(chord);
            Filter.SetShieldChord(shield);

            if (!string.Equals(TwitchChatClient.NormalizeChannel(old.Channel), TwitchChatClient.NormalizeChannel(next.Channel), StringComparison.Ordinal))
            {
                lock (_twitchLock)
                {
                    if (_twitchEnabled) RestartTwitchLocked(next.Channel);
                }
            }

            if (!string.Equals(Normalize(old.BindFileOverride), Normalize(next.BindFileOverride), StringComparison.OrdinalIgnoreCase))
                WatchBinds();
        }
    }

    public void OnGsi(string json)
    {
        if (GsiParser.TryParse(json, _utcNow(), out var state)) _game = state;
    }

    public IReadOnlyList<AudioDeviceDto> AudioDevices() =>
        Audio.AudioDevices.ListOutputs().Select(d => new AudioDeviceDto(d.Id, d.Name)).ToList();

    public string InstallGsi()
    {
        var steam = Cs2Paths.FindSteamPath() ?? throw new InvalidOperationException("Steam not found.");
        var dir = Cs2Paths.FindCs2InstallDir(steam) ?? throw new DirectoryNotFoundException("CS2 install folder not found.");
        return GsiConfig.Install(dir, _settings.Port);
    }

    public BindsDto Binds()
    {
        var map = _watcher?.Current ?? BindMap.Empty;
        return new BindsDto(_bindPath, map.KeyNamesByAction);
    }

    // ───────────────────────── command key setup ─────────────────────────

    /// <summary>
    /// A new key may only be chosen while nothing is journaled or waiting to be resent: the journal's binds are
    /// filtered against the command key, so a restore for a bind on the new key would never be sent, and restores
    /// tapped into an unconfirmed key would be dropped as sent.
    /// </summary>
    private void CheckKeyChangeAllowed(InputKey key, string name)
    {
        if (_journal.Keys.Count > 0 || _console.OutstandingCount > 0)
            throw new UserInputException("Finish running effects first (or press Panic with CS2 in front), then change the command key.");
        var baseline = _journal.Baseline;
        foreach (var bound in baseline.Binds.Keys.Concat(baseline.AppliedBinds.Keys))
            if (KeyNames.FromCs2(bound) == key)
                throw new UserInputException($"{name} has a bind the app changed and has not finished restoring; pick another command key.");
    }

    /// <summary>The key must be free in CS2 (our own setup bind is fine) and a keyboard key, so a bound key is never hijacked.</summary>
    private void CheckKeyUnbound(InputKey key, string name)
    {
        var map = _watcher?.Current ?? BindMap.Empty;
        foreach (var (bound, raw) in map.RawBindings)
        {
            if (KeyNames.FromCs2(bound) != key) continue;
            var value = raw.Trim().Trim('"');
            if (value.Equals("<unbound>", StringComparison.OrdinalIgnoreCase) || value.Length == 0) continue;
            if (value.Equals("exec cs2chaos/cmd", StringComparison.OrdinalIgnoreCase)) continue;
            throw new UserInputException($"{name} is bound to \"{value}\" in CS2; pick an unused key such as F13");
        }
    }

    public ConsoleInstallDto ConsoleInstall()
    {
        var key = _settings.CommandKey.Trim();
        if (ParseCommandKey(key) is not { } parsed) throw new UserInputException($"'{key}' is not a usable command key. Change it in Settings. {CommandKeyRangeMessage}");
        CheckKeyUnbound(parsed, key);
        var dir = SafeFindCs2Dir() ?? throw new DirectoryNotFoundException("CS2 install folder not found.");
        var cfg = ConsoleSetup.Install(dir);
        _cfgDir = cfg;
        _installed = true;
        return new ConsoleInstallDto(CmdFilePath(cfg), ConsoleSetup.ConsoleLine(key));
    }

    /// <summary>
    /// Turns the crosshair red for 2 s (from the moment the lines are sent), then restores it. Goes through
    /// <see cref="GameConsole.SetupTest"/>, which works before the setup is confirmed while <c>Ready</c> (what effects
    /// check) stays false, so the test never makes an effect available.
    /// </summary>
    public void ConsoleTest()
    {
        if (!_installed) throw new UserInputException("Install the command key first.");
        var red = new Dictionary<string, string>
        {
            ["cl_crosshaircolor"] = "5", ["cl_crosshaircolor_r"] = "255", ["cl_crosshaircolor_g"] = "0", ["cl_crosshaircolor_b"] = "0",
        };
        lock (_testLock)
        {
            if (!_console.SetupTest(red))
                throw new UserInputException(_console.UnavailableReason is "restore journal unreadable"
                    ? "The restore journal could not be read, so nothing is sent to CS2."
                    : "Could not read your crosshair settings from CS2's config files, so the test was not sent.");
            _testStarted = _utcNow();
            _testRestoreAt = null;
        }
    }

    /// <summary>Switches the panel and tray theme (from the tray menu; the panel saves it with its settings).</summary>
    public void SetTheme(string theme)
    {
        lock (_settingsLock)
        {
            var next = Clone(_settings);
            next.Theme = Themes.Normalize(theme);
            if (next.Theme == _settings.Theme) return;
            SettingsStore.Save(_settingsPath, next);
            _settings = next;
        }
    }

    public void ConsoleConfirm()
    {
        if (!_installed) throw new UserInputException("Install the command key first.");
        if (!_testSent) throw new UserInputException("Press Test first and check the crosshair turned red.");
        lock (_settingsLock)
        {
            var next = Clone(_settings);
            if (ParseCommandKey(next.CommandKey) is null) throw new InvalidOperationException("The command key in Settings is not valid.");
            next.CommandKeyConfirmed = true;
            SettingsStore.Save(_settingsPath, next);
            _settings = next;
        }
    }

    // ───────────────────────── panic / shutdown ─────────────────────────

    /// <summary>
    /// Pauses voting (so no new winner starts mid-panic), stops every effect, drops every block and mouse
    /// block from the filter (even if an effect's Stop failed), releases every injected key, restores every bind
    /// and cvar the console changed (queued; sent once CS2 can take it) and unmutes CS2. Each step runs even if
    /// another fails.
    /// </summary>
    /// <summary>
    /// The Streamer's Shield key: uses a shield on the newest running effect that isn't a rule about other effects.
    /// Nothing happens (and the shield is kept) when there is no shield or nothing to end.
    /// </summary>
    public string? UseShield()
    {
        try
        {
            var target = _engine.ActiveIds().Reverse()
                .FirstOrDefault(id => _catalog.Get(id) is { Category: not EffectCategory.Meta });
            if (target is null || !_votes.TakeShield()) return null;
            _engine.End(target);
            return target;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            return null;
        }
    }

    public (byte[] Jpeg, int Frame)? AdJpeg()
    {
        (byte[], int)? result = null;
        Ads.WithFrame((frame, view) =>
            result = (CS2Chaos.Screen.AdPainter.Jpeg(frame, view, CS2Chaos.Screen.AdPainter.Width, CS2Chaos.Screen.AdPainter.Height), view.Frame));
        return result;
    }

    /// <summary>The folder Ad Break plays videos from.</summary>
    public string AdFolder() => _settings.AdVideosFolder is { Length: > 0 } f ? f : Path.Combine(_baseDir, "videos");

    private static PanicChord? ParseShieldOrNull(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        try { return PanicChord.Parse(key); }
        catch (FormatException) { return null; }
    }

    public void Panic()
    {
        Safe(_vote.Pause);
        Safe(_votes.ClearPending);
        Safe(_engine.StopAll);
        Safe(Ads.Stop);
        Safe(Filter.ClearEffects);
        Safe(_injector.ReleaseAll);
        Safe(_console.RestoreAll);
        Safe(_mute.Unmute);
    }

    /// <summary>
    /// Stops ticking (waits up to 500 ms for a tick in progress), <see cref="Panic"/>, then stops the timer,
    /// owned services (hooks, injector), Twitch and the web server. Idempotent.
    /// </summary>
    public void Shutdown()
    {
        if (Interlocked.Exchange(ref _shutdown, 1) != 0) return;
        // A tick that got in before the flag could start an effect after Panic: let it finish first (bounded).
        var waited = Stopwatch.StartNew();
        while (Volatile.Read(ref _ticking) != 0 && waited.ElapsedMilliseconds < 500) Thread.Sleep(5);
        Panic();
        Safe(FlushConsoleOnExit);
        Safe(() => _timer?.Dispose());

        List<IDisposable> owned;
        lock (_owned) owned = _owned.ToList();
        foreach (var d in owned) Safe(d.Dispose);

        lock (_twitchLock)
        {
            _twitchEnabled = false;
            Safe(() => RestartTwitchLocked(""));
        }
        Safe(() => _watcher?.Dispose());

        var web = _web;
        _web = null;
        if (web is not null)
        {
            // Off the caller's thread: Shutdown may run on the UI thread, whose sync context would deadlock a blocking wait.
            Safe(() => Task.Run(async () =>
            {
                await web.StopAsync(new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token).ConfigureAwait(false);
                await web.DisposeAsync().ConfigureAwait(false);
            }).Wait(TimeSpan.FromSeconds(3)));
        }
    }

    public void Dispose() => Shutdown();

    /// <summary>
    /// Gets the restore lines out before exiting: ticks the console until it has written them or 1 s passed. Only while
    /// CS2 is in front; otherwise (or if the press never happens) the journal still holds them and the next start
    /// sends them.
    /// </summary>
    private void FlushConsoleOnExit()
    {
        if (!Cs2ForegroundSafe()) return;
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 1000)
        {
            _console.Tick();
            if (_console.PendingCount == 0) break;
            Thread.Sleep(20);
        }
    }

    // ───────────────────────── helpers ─────────────────────────

    private void RestartTwitchLocked(string channel)
    {
        var normalized = TwitchChatClient.NormalizeChannel(channel);
        if (_twitch is not null && normalized == _twitchChannel) return;

        var old = _twitch;
        _twitchCts?.Cancel();
        _twitchCts?.Dispose();
        _twitchCts = null;
        _twitch = null;
        _twitchChannel = "";
        if (old is not null) _ = old.DisposeAsync().AsTask();

        if (normalized.Length == 0 || !_twitchEnabled) return; // a blank channel would loop on JOIN forever

        var client = TwitchFactory(channel);
        client.Message += _vote.OnChat;
        var cts = new CancellationTokenSource();
        _twitch = client;
        _twitchCts = cts;
        _twitchChannel = normalized;
        _ = Task.Run(() => client.RunAsync(cts.Token));
    }

    private void WatchBinds()
    {
        lock (_bindLock)
        {
            if (Volatile.Read(ref _shutdown) != 0) return;
            var over = Normalize(_settings.BindFileOverride);
            string? path;
            try
            {
                path = over ?? (Cs2Paths.FindSteamPath() is { } steam ? Cs2Paths.FindBindFile(steam) : null);
            }
            catch (Exception ex)
            {
                path = null;
                _lastError = $"Bind file search failed: {ex.Message}";
            }

            var old = _watcher;
            BindWatcher? next = null;
            if (path is not null)
            {
                try
                {
                    next = new BindWatcher(path);
                    next.Changed += OnBindsChanged;
                }
                catch (Exception ex)
                {
                    _lastError = $"Could not watch bind file: {ex.Message}";
                    next = null;
                }
            }
            _bindPath = path;
            _watcher = next;
            try { old?.Dispose(); } catch (Exception) { }
        }
    }

    // Raised on a thread-pool thread by BindWatcher: must never throw. The map is read live from the watcher.
    private void OnBindsChanged(BindMap _)
    {
        try
        {
            var err = _watcher?.LastError;
            if (err is not null) _lastError = $"Bind file: {err}";
        }
        catch (Exception) { }
    }

    private AppSettings LoadSettings()
    {
        AppSettings s;
        try
        {
            FirstRun = !File.Exists(_settingsPath);
            s = SettingsStore.Load(_settingsPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _lastError = $"Could not read settings.json, using defaults: {ex.Message}";
            return Clamp(new AppSettings());
        }

        s = Clamp(s);
        if (FirstRun)
        {
            try { SettingsStore.Save(_settingsPath, s); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _lastError = $"Could not write settings.json: {ex.Message}";
            }
        }
        return s;
    }

    private PanicChord ParsePanicOrDefault(string key)
    {
        try { return PanicChord.Parse(key); }
        catch (FormatException ex)
        {
            _lastError = $"Invalid panic key, using {DefaultPanicKey}: {ex.Message}";
            return PanicChord.Parse(DefaultPanicKey);
        }
    }

    private static string? Normalize(string? path) => string.IsNullOrWhiteSpace(path) ? null : path.Trim();

    private static AppSettings Clone(AppSettings s) =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s)) ?? new AppSettings();

    /// <summary>Clamps to sane ranges and fills nulls (JSON may carry null for non-nullable members).</summary>
    public static AppSettings Clamp(AppSettings s)
    {
        s.Channel = (s.Channel ?? "").Trim();
        s.Port = Math.Clamp(s.Port, 1024, 65535);
        s.VoteSeconds = Math.Clamp(s.VoteSeconds, 5, 300);
        s.CooldownSeconds = Math.Clamp(s.CooldownSeconds, 0, 300);
        s.SoundVolume = float.IsFinite(s.SoundVolume) ? Math.Clamp(s.SoundVolume, 0f, 1f) : 0.8f;
        if (string.IsNullOrWhiteSpace(s.PanicKey)) s.PanicKey = DefaultPanicKey;
        s.SoundDeviceId = string.IsNullOrWhiteSpace(s.SoundDeviceId) ? null : s.SoundDeviceId;
        s.BindFileOverride = Normalize(s.BindFileOverride);
        s.CommandKey = string.IsNullOrWhiteSpace(s.CommandKey) ? DefaultCommandKey : s.CommandKey.Trim();
        s.Theme = Themes.Normalize(s.Theme);
        s.OverlayTheme = Themes.Normalize(s.OverlayTheme);
        s.OverlayScale = s.OverlayScale == 0 ? 100 : Math.Clamp(s.OverlayScale, AppSettings.MinOverlayScale, AppSettings.MaxOverlayScale);
        s.MaxDisconnectsPerMatch = Math.Clamp(s.MaxDisconnectsPerMatch, AppSettings.NoDisconnectLimit, 3);
        s.AdVideosFolder = Normalize(s.AdVideosFolder);
        s.ShieldKey = (s.ShieldKey ?? "").Trim();
        s.Effects ??= new();
        foreach (var key in s.Effects.Keys.ToList())
        {
            var e = s.Effects[key] ?? new EffectSetting();
            if (e.DurationSeconds is { } d) e.DurationSeconds = double.IsFinite(d) ? Math.Clamp(d, 1, 120) : null;
            s.Effects[key] = e;
        }
        return s;
    }
}
