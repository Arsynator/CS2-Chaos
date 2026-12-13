using System.Collections.Concurrent;
using System.Text.Json.Serialization;

namespace CS2Chaos.Effects;

/// <summary>
/// A quick-time event as the overlay and the game window draw it. Kind is "press", "mash", "captcha", "human", "simon", "maths", "terms", "typing" or "rhythm"; State is
/// "running", "passed" or "failed". <see cref="Key"/> changes whenever the picture does (the timer in tenths).
/// </summary>
public sealed record QteView(string Id, string Kind, string Title, string Text, string Prompt, string Typed,
    int Count, int Target, double TimeLeft, double TimeTotal, string State)
{
    [JsonIgnore]
    public string Key => $"{Id}|{State}|{Prompt}|{Typed}|{Count}|{(int)Math.Ceiling(TimeLeft * 10)}";
}

/// <summary>Where a quick-time event is shown: over the game for the streamer and on the overlay for viewers.</summary>
public interface IQteHud
{
    void Show(QteView view);
    void Clear(string id);
}

public sealed class NoQteHud : IQteHud
{
    public static readonly NoQteHud Instance = new();
    public void Show(QteView view) { }
    public void Clear(string id) { }
}

/// <summary>Leaves the match: CS2's <c>disconnect</c> through the console, else a key bound to it.</summary>
public static class Disconnect
{
    public const string Command = "disconnect";

    public static string? WhyUnavailable(EffectContext ctx)
    {
        if (!ctx.Console.Ready && ctx.Binds().FirstKeyFor(Command) is null) return ctx.Console.UnavailableReason ?? ConsoleEffectBase.NotReadyReason;
        return ctx.Guard.WhyNot() is { } why ? "safeguard: " + why : null;
    }

    /// <summary>Disconnects unless the safeguard says no now; returns whether it did.</summary>
    public static bool Run(EffectContext ctx)
    {
        if (ctx.Guard.WhyNot() is not null) return false;
        if (ctx.Console.Ready) ctx.Console.Run(Command);
        else if (ctx.Binds().FirstKeyFor(Command) is { } key) ctx.Injector.Tap(key, 60);
        else return false;
        ctx.Guard.Disconnected();
        return true;
    }
}

/// <summary>Rage Quit: disconnects from the match at once.</summary>
public sealed class RageQuitEffect : IEffect, IPerActivation
{
    private bool _done;
    public string Id => "rage_quit";
    public string Name => "Rage Quit";
    public EffectCategory Category => EffectCategory.Force;
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(1);
    /// <summary>Off until the streamer switches it on: leaving a competitive match gets an abandon cooldown.</summary>
    public bool EnabledByDefault => false;
    public string? WhyUnavailable(EffectContext ctx) => Disconnect.WhyUnavailable(ctx);
    public void ResetActivation() => _done = false;

    public void Start(EffectContext ctx)
    {
        if (_done) return;
        _done = true;
        Disconnect.Run(ctx);
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>
/// A quick-time event: while it runs every key press goes to it (not to CS2; releases still do, and Escape and the
/// panic chord work as always). Pass it in time, or the streamer is disconnected. The result shows for
/// <see cref="ResultSeconds"/>; a failure disconnects after it. A pause (death, alt-tab) gives the keyboard back and
/// restarts the timer when it resumes. Off by default, like Rage Quit.
/// </summary>
public abstract class QteEffect : IEffect, IPerActivation, IDecidedEffect, IEffectNote, IWaitsForTurn
{
    public const double ResultSeconds = 1.2;
    /// <summary>Key presses in the first moment are ignored: they were meant for the game.</summary>
    public const double GraceSeconds = 0.25;
    public const string PassedNote = "Passed";
    public const string FailedNote = "Failed: disconnecting";

    protected enum Outcome { Running, Passed, Failed }

    private readonly ConcurrentQueue<int> _keys = new();
    private Outcome _outcome;
    private double _resultLeft, _sinceStart;
    private bool _setUp, _capturing, _done, _disconnected;

    protected QteEffect(string id, string name) { Id = id; Name = name; }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Qte;
    /// <summary>Only a cap: the event ends itself.</summary>
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(MaxSeconds + ResultSeconds + 3);
    public bool EnabledByDefault => false;
    public string? Note { get; private set; }

    /// <summary>Longest time the event can take while running.</summary>
    protected abstract double MaxSeconds { get; }
    protected abstract string Kind { get; }

    public virtual string? WhyUnavailable(EffectContext ctx) =>
        ctx.Filter.CapturedByOther(this) ? "another quick-time event is on" : Disconnect.WhyUnavailable(ctx);

    public void ResetActivation()
    {
        _outcome = Outcome.Running;
        _setUp = _capturing = _done = _disconnected = false;
        _resultLeft = 0;
        Note = null;
        while (_keys.TryDequeue(out _)) { }
    }

    /// <summary>Rolls the challenge, once per activation.</summary>
    protected abstract void Setup(EffectContext ctx);
    /// <summary>Back to the start of the clock (first start and every resume).</summary>
    protected abstract void Restart();
    /// <summary>One key press (virtual-key code) while running.</summary>
    protected abstract void OnKey(int vk);
    /// <summary>Time passes; return true when it ran out.</summary>
    protected abstract bool Advance(double seconds);
    protected abstract QteView View(string state);

    protected void Pass() => _outcome = Outcome.Passed;
    protected void Fail() => _outcome = Outcome.Failed;
    protected bool Running => _outcome == Outcome.Running;

    public void Start(EffectContext ctx)
    {
        if (_done) return;
        if (_outcome == Outcome.Failed) { DisconnectOnce(ctx); _done = true; return; } // resumed after failing
        if (_outcome == Outcome.Passed) { _done = true; return; }
        if (!ctx.Filter.BeginCapture(this, vk => _keys.Enqueue(vk))) { _done = true; return; } // another one has the keys
        _capturing = true;
        while (_keys.TryDequeue(out _)) { }
        if (!_setUp) { Setup(ctx); _setUp = true; }
        Restart();
        _sinceStart = 0;
        ctx.Qte.Show(View("running"));
    }

    public void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_done) return;
        if (_outcome != Outcome.Running)
        {
            _resultLeft -= dt.TotalSeconds;
            if (_resultLeft > 1e-9) return;
            if (_outcome == Outcome.Failed) DisconnectOnce(ctx);
            _done = true;
            ctx.Qte.Clear(Id);
            return;
        }
        _sinceStart += dt.TotalSeconds;
        while (_keys.TryDequeue(out var vk))
        {
            if (_sinceStart < GraceSeconds) continue;
            OnKey(vk);
            if (_outcome != Outcome.Running) break;
        }
        if (_outcome == Outcome.Running && Advance(dt.TotalSeconds)) Fail();
        if (_outcome != Outcome.Running)
        {
            Release(ctx);
            _resultLeft = ResultSeconds;
            Note = _outcome == Outcome.Passed ? PassedNote : FailedNote;
            ctx.Qte.Show(View(_outcome == Outcome.Passed ? "passed" : "failed"));
            return;
        }
        ctx.Qte.Show(View("running"));
    }

    public void Stop(EffectContext ctx)
    {
        Release(ctx);
        ctx.Qte.Clear(Id);
        if (_outcome == Outcome.Failed) { DisconnectOnce(ctx); _done = true; }
        else if (_outcome == Outcome.Passed) _done = true;
    }

    /// <summary>Two events can be waiting at once (Hydra, or both won while the streamer was dead): one at a time.</summary>
    public bool CanStartNow(EffectContext ctx) => _done || !ctx.Filter.CapturedByOther(this);

    public void Decided(EffectContext ctx) { }
    public void TickDecided(EffectContext ctx, TimeSpan dt) { }
    public bool Finished(EffectContext ctx) => _done;

    private void Release(EffectContext ctx)
    {
        if (!_capturing) return;
        _capturing = false;
        ctx.Filter.EndCapture(this);
    }

    public const string SparedNote = "Failed, but the safeguard kept you in";

    private void DisconnectOnce(EffectContext ctx)
    {
        if (_disconnected) return;
        _disconnected = true;
        if (!Disconnect.Run(ctx)) Note = SparedNote;
    }

    // ---------- keys ----------

    public const int VkBack = 0x08, VkReturn = 0x0D;

    /// <summary>The letter or digit of a virtual-key code (layout-aware: Windows maps the letters), else null.</summary>
    public static char? CharOf(int vk) => vk switch
    {
        >= 0x41 and <= 0x5A => (char)vk,          // A-Z
        >= 0x30 and <= 0x39 => (char)vk,          // 0-9
        >= 0x60 and <= 0x69 => (char)('0' + vk - 0x60), // numpad 0-9
        _ => null,
    };

    /// <summary>Movement keys: pressing them is never a wrong answer (the streamer was walking).</summary>
    public static bool IsMovement(char c) => c is 'W' or 'A' or 'S' or 'D';
}

/// <summary>Press the Button: four keys in a row, each within <see cref="PromptSeconds"/>; a wrong key fails.</summary>
public sealed class QtePressEffect : QteEffect
{
    public const int Prompts = 4;
    public const double PromptSeconds = 1.8;
    public const string Pool = "QERFGZXCVTBHYUJ";
    private string _keys = "";
    private int _index;
    private double _left;

    public QtePressEffect() : base("qte_press", "Press the Button") { }

    protected override double MaxSeconds => Prompts * PromptSeconds;
    protected override string Kind => "press";

    protected override void Setup(EffectContext ctx)
    {
        var chars = new char[Prompts];
        for (int i = 0; i < Prompts; i++)
        {
            char c;
            do c = Pool[ctx.Rng.Next(Pool.Length)]; while (i > 0 && c == chars[i - 1]);
            chars[i] = c;
        }
        _keys = new string(chars);
        _index = 0;
    }

    protected override void Restart() => _left = PromptSeconds;

    protected override void OnKey(int vk)
    {
        if (CharOf(vk) is not { } c || IsMovement(c)) return; // only letters and digits answer
        if (c != _keys[_index]) { Fail(); return; }
        _index++;
        _left = PromptSeconds;
        if (_index >= Prompts) Pass();
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "PRESS", "", _keys.Length > 0 ? _keys[Math.Min(_index, Prompts - 1)].ToString() : "",
        "", Math.Min(_index, Prompts), Prompts, Math.Max(0, _left), PromptSeconds, state);
}

/// <summary>Mash It: one key <see cref="Target"/> times in <see cref="Seconds"/> (held autorepeat doesn't count).</summary>
public sealed class QteMashEffect : QteEffect
{
    public const int Target = 25;
    public const double Seconds = 5.0;
    public const string Pool = "EFQRGZXCV";
    private char _key;
    private int _count;
    private double _left;

    public QteMashEffect() : base("qte_mash", "Mash It") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "mash";

    protected override void Setup(EffectContext ctx) => _key = Pool[ctx.Rng.Next(Pool.Length)];

    protected override void Restart() { _left = Seconds; _count = 0; }

    protected override void OnKey(int vk)
    {
        if (CharOf(vk) != _key) return;
        if (++_count >= Target) Pass();
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) =>
        new(Id, Kind, "MASH", "", _key.ToString(), "", _count, Target, Math.Max(0, _left), Seconds, state);
}

/// <summary>
/// Virus Alert: a fake security pop-up with a code to type in <see cref="Seconds"/>. Backspace deletes; a full wrong
/// code is cleared (try again while time lasts).
/// </summary>
public sealed class QteCaptchaEffect : QteEffect
{
    public const int Length = 5;
    public const double Seconds = 15.0;
    /// <summary>No look-alikes (I/1, O/0, Q).</summary>
    public const string Alphabet = "ABCDEFGHJKLMNPRSTUVXYZ23456789";
    private string _code = "", _typed = "";
    private int _viruses;
    private double _left;

    public QteCaptchaEffect() : base("qte_captcha", "Virus Alert") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "captcha";

    protected override void Setup(EffectContext ctx)
    {
        var chars = new char[Length];
        for (int i = 0; i < Length; i++) chars[i] = Alphabet[ctx.Rng.Next(Alphabet.Length)];
        _code = new string(chars);
        _viruses = 2 + ctx.Rng.Next(48);
    }

    protected override void Restart() { _left = Seconds; _typed = ""; }

    protected override void OnKey(int vk)
    {
        if (vk == VkBack) { if (_typed.Length > 0) _typed = _typed[..^1]; return; }
        if (CharOf(vk) is not { } c) return;
        _typed += c;
        if (_typed.Length < Length) return;
        if (_typed == _code) Pass();
        else _typed = ""; // wrong: start over, the clock keeps running
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "VIRUS DETECTED",
        $"{_viruses} threats found on this PC. Type the code to remove them or you will be disconnected.",
        _code, _typed, _typed.Length, Length, Math.Max(0, _left), Seconds, state);
}

/// <summary>
/// Prove You're Human: a picture captcha. Nine tiles, "select all squares with ...": the number keys toggle tiles,
/// Enter verifies. A wrong answer deals a new grid ("Please try again") while the clock keeps running.
/// The view carries the tiles as <c>Text</c> (one symbol each), the selection as <c>Typed</c> ("010000100"), the
/// thing to find as <c>Prompt</c> and the attempt as <c>Count</c>.
/// </summary>
public sealed class QteHumanEffect : QteEffect
{
    public const int Tiles = 9;
    public const double Seconds = 20.0;
    /// <summary>What a tile can show: the name asked for and its symbol (Segoe UI Symbol).</summary>
    public static readonly (string Name, char Symbol)[] Things =
    {
        ("stars", '★'), ("hearts", '♥'), ("umbrellas", '☂'), ("planes", '✈'), ("anchors", '⚓'),
        ("horses", '♞'), ("phones", '☎'), ("snowflakes", '❄'), ("scissors", '✂'), ("music notes", '♫'),
    };

    private Random _rng = new();
    private int _thing, _attempt;
    private char[] _tiles = new char[Tiles];
    private bool[] _picked = new bool[Tiles];
    private double _left;

    public QteHumanEffect() : base("qte_human", "Prove You're Human") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "human";

    protected override void Setup(EffectContext ctx) => _rng = new Random(ctx.Rng.Next());

    protected override void Restart() { _left = Seconds; _attempt = 0; Deal(); }

    /// <summary>A new grid: 2-4 tiles show the thing asked for, the rest something else.</summary>
    private void Deal()
    {
        _attempt++;
        int previous = _thing;
        do _thing = _rng.Next(Things.Length); while (_attempt > 1 && _thing == previous);
        int want = 2 + _rng.Next(3);
        var order = Enumerable.Range(0, Tiles).OrderBy(_ => _rng.Next()).ToArray();
        for (int i = 0; i < Tiles; i++)
        {
            int other;
            do other = _rng.Next(Things.Length); while (other == _thing);
            _tiles[order[i]] = i < want ? Things[_thing].Symbol : Things[other].Symbol;
        }
        _picked = new bool[Tiles];
    }

    /// <summary>Tile index (0-8) for keys 1-9 on the number row or the numpad.</summary>
    public static int? TileOf(int vk) => vk switch
    {
        >= 0x31 and <= 0x39 => vk - 0x31,
        >= 0x61 and <= 0x69 => vk - 0x61,
        _ => null,
    };

    protected override void OnKey(int vk)
    {
        if (TileOf(vk) is { } t) { _picked[t] = !_picked[t]; return; }
        if (vk != VkReturn) return;
        char want = Things[_thing].Symbol;
        bool right = true;
        for (int i = 0; i < Tiles; i++) right &= _picked[i] == (_tiles[i] == want);
        if (right) Pass();
        else Deal();
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "Select all squares with", new string(_tiles),
        Things[_thing].Name, string.Concat(_picked.Select(p => p ? '1' : '0')), _attempt, Tiles,
        Math.Max(0, _left), Seconds, state);
}

public static class QteEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new RageQuitEffect(), new QtePressEffect(), new QteMashEffect(), new QteCaptchaEffect(), new QteHumanEffect(),
        new QteSimonEffect(), new QteMathsEffect(), new QteTermsEffect(), new QteTypingEffect(), new QteRhythmEffect(),
    };
}
