using System.Globalization;
using CS2Chaos.Binds;
using CS2Chaos.Console;

namespace CS2Chaos.Effects;

/// <summary>
/// Base for effects that drive CS2 through <see cref="IGameConsole"/>. Owner string for every console call = <see cref="InputEffectBase.Id"/>.
/// <list type="bullet">
/// <item><see cref="WhyUnavailable"/>: <see cref="NotReadyReason"/> when the console is not ready, then the bind check of
/// <see cref="InputEffectBase.RequiredActions"/> (only if any are listed; default none), then <see cref="WhyElseUnavailable"/>.</item>
/// <item><see cref="Stop"/>: <c>ctx.Console.Restore(Id)</c>. Overrides must call <c>base.Stop(ctx)</c>. Restoring an owner
/// that changed nothing is a no-op, so Stop may always call it (pause, end, panic).</item>
/// </list>
/// Pause/resume = Stop then Start again: Start must re-apply its change (the restore already ran).
/// </summary>
public abstract class ConsoleEffectBase : InputEffectBase
{
    public const string NotReadyReason = "command key not set up";
    public const string SensitivityUnknownReason = "sensitivity unknown";

    protected ConsoleEffectBase(string id, string name, EffectCategory category, double seconds)
        : base(id, name, category, seconds) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public override string? WhyUnavailable(EffectContext ctx)
    {
        if (!ctx.Console.Ready) return ctx.Console.UnavailableReason ?? NotReadyReason;
        if (RequiredActions.Count > 0 && base.WhyUnavailable(ctx) is { } r) return r;
        return WhyElseUnavailable(ctx);
    }

    /// <summary>Effect-specific reason (checked after console readiness); null = can run.</summary>
    protected virtual string? WhyElseUnavailable(EffectContext ctx) => null;

    public override void Stop(EffectContext ctx) => ctx.Console.Restore(Id);
}

/// <summary>
/// Sets cvars for the duration (Start → <c>SetCvars(Id, values)</c>, Stop → <c>Restore(Id)</c>). The value function
/// returns null when it can't compute the values (e.g. an original is unknown): the effect is then unavailable with
/// <c>unknownReason</c> and Start sets nothing. It is re-evaluated on every Start, so a resume uses the true original
/// again (the journal keeps it).
/// </summary>
public class CvarEffect : ConsoleEffectBase
{
    private readonly Func<EffectContext, IReadOnlyDictionary<string, string>?> _values;
    private readonly string _unknownReason;

    public CvarEffect(string id, string name, EffectCategory category, double seconds,
        Func<EffectContext, IReadOnlyDictionary<string, string>?> values, string unknownReason = SensitivityUnknownReason)
        : base(id, name, category, seconds)
    {
        _values = values;
        _unknownReason = unknownReason;
    }

    protected override string? WhyElseUnavailable(EffectContext ctx) => _values(ctx) is null ? _unknownReason : null;

    public override void Start(EffectContext ctx)
    {
        var v = _values(ctx);
        if (v is { Count: > 0 }) ctx.Console.SetCvars(Id, v);
    }
}

/// <summary>
/// Holds a +action through the console (<c>Apply(Id, "+x", "-x")</c>) and filter-blocks every keyboard key bound to it,
/// so the user's own release can't cancel it. Stop: <c>Restore(Id)</c> + remove the blocks (held keys are re-pressed
/// untracked only while CS2 is focused). Does not need the action to be bound. Category Force.
/// </summary>
public sealed class HeldActionEffect : ConsoleEffectBase
{
    private readonly string _action;

    /// <param name="action">A "+" action, e.g. "+forward"; the release is the same name with "-".</param>
    public HeldActionEffect(string id, string name, double seconds, string action)
        : base(id, name, EffectCategory.Force, seconds)
    {
        if (!action.StartsWith('+')) throw new ArgumentException("must be a + action", nameof(action));
        _action = action;
    }

    public override void Start(EffectContext ctx)
    {
        if (!ctx.Console.Ready) return; // blocking the keys without the hold would just be a block effect
        ctx.Console.Apply(Id, _action, "-" + _action[1..]);
        BlockKeyboardKeys(ctx, BindKeys.KeyboardKeysFor(ctx.Binds(), _action));
    }

    public override void Stop(EffectContext ctx)
    {
        base.Stop(ctx);
        UnblockKeys(ctx);
    }
}

/// <summary>
/// dt-driven repeating timer with a random interval in [min, max] (no wall-clock timers). Keep one per effect instance;
/// call <see cref="Reset"/> from <see cref="IPerActivation.ResetActivation"/>. Pausing simply stops calling Advance,
/// so the countdown resumes where it left off.
/// </summary>
public sealed class RandomInterval
{
    private readonly double _min, _max;
    private double _elapsed;
    private double _next = -1;

    public RandomInterval(double minSeconds, double maxSeconds)
    {
        if (minSeconds <= 0 || maxSeconds < minSeconds) throw new ArgumentOutOfRangeException(nameof(minSeconds));
        _min = minSeconds;
        _max = maxSeconds;
    }

    public void Reset() { _elapsed = 0; _next = -1; }

    /// <summary>
    /// Advances by <paramref name="dt"/>; true when the current interval has elapsed (then a new one is drawn).
    /// Fires at most once per call; the overshoot carries over (capped so a long frame can't cause a burst).
    /// The first fire is one interval after the first Advance, not immediately.
    /// </summary>
    public bool Advance(Random rng, TimeSpan dt)
    {
        if (_next < 0) _next = Draw(rng);
        _elapsed += dt.TotalSeconds;
        if (_elapsed < _next) return false;
        _elapsed -= _next;
        _next = Draw(rng);
        if (_elapsed >= _next) _elapsed = 0;
        return true;
    }

    private double Draw(Random rng) => _min + rng.NextDouble() * (_max - _min);
}

/// <summary>
/// A one-shot timeline: cue i fires once when the elapsed time reaches its offset. Keep one per effect instance;
/// <see cref="Reset"/> restarts it (new activation, or a deliberate restart on resume). Typical use:
/// <code>
/// Start: foreach (var i in _cues.Advance(TimeSpan.Zero)) Fire(ctx, i);   // fires cues at 0 s
/// Tick:  foreach (var i in _cues.Advance(dt)) Fire(ctx, i);
/// </code>
/// </summary>
public sealed class CueSequence
{
    private readonly double[] _at;

    /// <param name="secondsFromStart">Cue offsets, ascending.</param>
    public CueSequence(params double[] secondsFromStart) => _at = secondsFromStart;

    public double Elapsed { get; private set; }

    /// <summary>Index of the next cue that has not fired.</summary>
    public int Next { get; private set; }

    public bool Done => Next >= _at.Length;

    public void Reset() { Elapsed = 0; Next = 0; }

    /// <summary>Marks every cue as fired (e.g. the effect finished early) so nothing fires later.</summary>
    public void Finish() => Next = _at.Length;

    /// <summary>Advances time and returns the indices of cues that became due, in order (each fires once).</summary>
    public IReadOnlyList<int> Advance(TimeSpan dt)
    {
        Elapsed += dt.TotalSeconds;
        List<int>? due = null;
        while (Next < _at.Length && Elapsed >= _at[Next] - 1e-9) (due ??= new()).Add(Next++);
        return due ?? (IReadOnlyList<int>)Array.Empty<int>();
    }
}

/// <summary>Number formatting/parsing for cvars and degree → mouse-count math.</summary>
public static class ConsoleMath
{
    /// <summary>Defaults for <see cref="CountsForDegrees"/> ONLY. Never use them to compute a value that gets set.</summary>
    public const double DefaultSensitivity = 1, DefaultYaw = 0.022, DefaultPitch = 0.022;

    /// <summary>Invariant culture, fixed <paramref name="decimals"/> (e.g. 3.75, 4 → "3.7500").</summary>
    public static string Format(double v, int decimals) =>
        v.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>Invariant culture, no exponent, trailing zeros trimmed (e.g. -0.022 → "-0.022").</summary>
    public static string FormatTrimmed(double v) => v.ToString("0.##########", CultureInfo.InvariantCulture);

    /// <summary>Parses a cvar value (invariant); null when missing or not a finite number.</summary>
    public static double? Parse(string? s) =>
        s is not null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? v
            : null;

    /// <summary>The cvar's original as a number (<see cref="IGameConsole.OriginalCvar"/>); null when unknown or non-numeric.</summary>
    public static double? Original(IGameConsole console, string name) => Parse(console.OriginalCvar(name));

    /// <summary>
    /// Mouse counts for <paramref name="degrees"/> of yaw (or pitch): deg / (sensitivity · |m_yaw|). Uses the originals,
    /// falling back to the defaults when unknown — fine for MoveMouse amounts, never for a value that gets set.
    /// </summary>
    public static double CountsForDegrees(IGameConsole console, double degrees, bool pitch = false)
    {
        var sens = Original(console, "sensitivity") is { } s && s > 0 ? s : DefaultSensitivity;
        var factor = Original(console, pitch ? "m_pitch" : "m_yaw") is { } f && f != 0 ? Math.Abs(f) : (pitch ? DefaultPitch : DefaultYaw);
        return degrees / (sens * factor);
    }
}

/// <summary>Which keys are bound to an action, split by how they can be blocked.</summary>
public static class BindKeys
{
    /// <summary>Chat and console must always work (spec): keys bound to these are never blocked or unbound.</summary>
    public static readonly IReadOnlyList<string> NeverBlockActions = new[] { "messagemode", "messagemode2", "toggleconsole" };

    /// <summary>Mouse buttons and wheel: invisible to the hooks (raw input), so they are blocked by unbinding via the console.</summary>
    public static readonly IReadOnlyList<string> MouseKeyNames =
        new[] { "MOUSE1", "MOUSE2", "MOUSE3", "MOUSE4", "MOUSE5", "MWHEELUP", "MWHEELDOWN" };

    /// <summary>Actions of a raw bind value, as BindMap reads them: "+jump; messagemode" → ["+jump", "messagemode"].</summary>
    public static IReadOnlyList<string> ActionsOf(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();
        var list = new List<string>();
        foreach (var part in raw.Split(';'))
        {
            var t = part.Trim();
            if (t.Length == 0) continue;
            var action = t.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
            if (!action.Equals("<unbound>", StringComparison.OrdinalIgnoreCase)) list.Add(action);
        }
        return list;
    }

    /// <summary>
    /// Mouse key names whose ORIGINAL bind (journal-aware, <see cref="IGameConsole.OriginalBind"/>) contains any of
    /// <paramref name="actions"/>, minus keys that also carry chat/console. Using the original means a bind CS2 saved
    /// while we had it overridden (and the watcher reloaded) is still found.
    /// </summary>
    public static IReadOnlyList<string> MouseKeysFor(IGameConsole console, IEnumerable<string> actions)
    {
        var wanted = actions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var key in MouseKeyNames)
        {
            var acts = ActionsOf(console.OriginalBind(key));
            if (acts.Any(wanted.Contains) && !acts.Any(a => NeverBlockActions.Contains(a, StringComparer.OrdinalIgnoreCase)))
                result.Add(key);
        }
        return result;
    }

    /// <summary>Keyboard keys (kind <see cref="InputKind.Key"/>) bound to any of <paramref name="actions"/>, minus chat/console keys.</summary>
    public static IReadOnlyList<InputKey> KeyboardKeysFor(BindMap binds, IEnumerable<string> actions)
    {
        var keep = NeverBlockActions.SelectMany(binds.KeysFor).ToHashSet();
        return actions.SelectMany(binds.KeysFor)
            .Where(k => k.Kind == InputKind.Key && !keep.Contains(k))
            .Distinct()
            .ToList();
    }

    public static IReadOnlyList<InputKey> KeyboardKeysFor(BindMap binds, string action) => KeyboardKeysFor(binds, new[] { action });
}
