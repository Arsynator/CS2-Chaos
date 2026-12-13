namespace CS2Chaos.Effects;

/// <summary>What a screen layer draws (see <c>ScreenPainter</c>); its fade over time is <see cref="ScreenLook.Alpha"/>.</summary>
public enum ScreenKind
{
    Tunnel, Blinding, Sleepy, Cracked, Mud, Ads, LowHealth, NightVision,
    /// <summary>Windows Update: the step is the percent shown.</summary>
    Update,
    Cinema,
    /// <summary>Snow and Rain are looping animations: the step is the frame (0..<see cref="ScreenLook.Frames"/>-1).</summary>
    Snow, Rain,
    /// <summary>Low Battery: the step is how far the screen has dimmed (1..<see cref="LowBatteryEffect.Steps"/>).</summary>
    Battery,
    /// <summary>The disconnect safeguard's reconnect countdown: the step is the seconds left.</summary>
    Reconnect,
    /// <summary>Hot Potato's countdown near the crosshair: the step is the seconds left (0 = dropped).</summary>
    HotPotato,
}

/// <summary>
/// Screen layers drawn over the game (a click-through window on top of CS2) and on the OBS overlay. A layer is drawn
/// from its kind, seed and step only, so both places draw the same picture; <see cref="SetStep"/> redraws it (Pop-up
/// Ads adds one ad per step).
/// </summary>
public interface IScreenHud
{
    void Show(string id, ScreenKind kind, int seed, int step = 0);
    void SetStep(string id, int step);
    void Clear(string id);
}

public sealed class NoScreenHud : IScreenHud
{
    public static readonly NoScreenHud Instance = new();
    public void Show(string id, ScreenKind kind, int seed, int step = 0) { }
    public void SetStep(string id, int step) { }
    public void Clear(string id) { }
}

/// <summary>
/// How opaque a layer is <c>t</c> seconds after it was shown (0..1). The picture itself never changes over time, only
/// this, so the window over the game only has to change its opacity. Mirrored in overlay.js (screenAlpha): keep both
/// the same. Nothing flickers faster than about once a second.
/// </summary>
public static class ScreenLook
{
    public const double SleepyCycle = 4.2, HeartbeatPeriod = 0.85, UpdateCycle = 6;
    /// <summary>Frames of the snow and rain loops, and how many per second.</summary>
    public const int Frames = 24, Fps = 8;

    public static double Alpha(ScreenKind kind, double t)
    {
        t = Math.Max(0, t);
        switch (kind)
        {
            case ScreenKind.Tunnel: return Math.Min(1, t / 0.6);
            case ScreenKind.Blinding: return t < 0.15 ? t / 0.15 * 0.95 : 0.35 + 0.6 * Math.Exp(-(t - 0.15) / 2.5);
            case ScreenKind.Sleepy:
                var p = t % SleepyCycle;
                if (p < 2.4) return 0;
                if (p < 3.2) return (p - 2.4) / 0.8;
                if (p < 3.6) return 1;
                return 1 - (p - 3.6) / 0.6;
            case ScreenKind.LowHealth:
                var q = t % HeartbeatPeriod;
                var beat = Math.Exp(-Math.Pow((q - 0.2) / 0.1, 2)) + 0.6 * Math.Exp(-Math.Pow((q - 0.45) / 0.1, 2));
                return Math.Min(1, t / 0.3) * (0.5 + 0.5 * Math.Min(1, beat));
            case ScreenKind.Mud: return Math.Min(1, t / 0.15);
            case ScreenKind.NightVision: return Math.Min(1, t / 0.4);
            case ScreenKind.Update:
                // Up for 3.6 s, then fades away and back over 2.4 s: you get glimpses of the game.
                var u = t % UpdateCycle;
                if (u < 0.5) return u / 0.5 * 0.97;
                if (u < 3.6) return 0.97;
                if (u < 4.4) return 0.97 * (1 - (u - 3.6) / 0.8);
                return 0;
            case ScreenKind.Cinema: return Math.Min(1, t / 0.8);
            case ScreenKind.Snow or ScreenKind.Rain: return Math.Min(1, t / 1.0);
            default: return 1;
        }
    }
}

/// <summary>Shows one screen layer for the duration (hidden while paused). The seed is drawn once per activation.</summary>
public class ScreenEffect : InputEffectBase, IPerActivation
{
    protected readonly ScreenKind Kind;
    protected int Seed;
    protected int Step;

    public ScreenEffect(string id, string name, double seconds, ScreenKind kind)
        : base(id, name, EffectCategory.Screen, seconds) => Kind = kind;

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public virtual void ResetActivation() { Seed = 0; Step = 0; }

    public override void Start(EffectContext ctx)
    {
        if (Seed == 0) Seed = ctx.Rng.Next(1, int.MaxValue);
        ctx.Screen.Show(Id, Kind, Seed, Step);
    }

    public override void Stop(EffectContext ctx) => ctx.Screen.Clear(Id);
}

/// <summary>Fake pop-up ads stack up: one at the start, then one more every 1.5-2.5 s, up to <see cref="MaxAds"/>.</summary>
public sealed class PopupAdsEffect : ScreenEffect
{
    public const int MaxAds = 7;
    private readonly RandomInterval _next = new(1.5, 2.5);

    public PopupAdsEffect() : base("popup_ads", "Pop-up Ads", 15, ScreenKind.Ads) { }

    public override void ResetActivation() { base.ResetActivation(); Step = 1; _next.Reset(); }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (Step >= MaxAds || !_next.Advance(ctx.Rng, dt)) return;
        Step++;
        ctx.Screen.SetStep(Id, Step);
    }
}

/// <summary>Windows Update: a full blue update screen that comes and goes; the percent creeps up each time it returns.</summary>
public sealed class WindowsUpdateEffect : ScreenEffect
{
    private double _t;

    public WindowsUpdateEffect() : base("windows_update", "Windows Update", 18, ScreenKind.Update) { }

    public override void ResetActivation() { base.ResetActivation(); Step = 0; _t = 0; }

    public override void Start(EffectContext ctx)
    {
        if (Step == 0) Step = ctx.Rng.Next(12, 40);
        _t = 0;
        base.Start(ctx);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        var before = (int)(_t / ScreenLook.UpdateCycle);
        _t += dt.TotalSeconds;
        if ((int)(_t / ScreenLook.UpdateCycle) == before) return;
        Step = Math.Min(99, Step + ctx.Rng.Next(4, 15)); // a new percent while it is hidden
        ctx.Screen.SetStep(Id, Step);
    }
}

/// <summary>Snow or rain falling over the screen: a loop of <see cref="ScreenLook.Frames"/> frames.</summary>
public sealed class WeatherEffect : ScreenEffect
{
    private double _t;

    public WeatherEffect(string id, string name, ScreenKind kind) : base(id, name, 15, kind) { }

    public override void ResetActivation() { base.ResetActivation(); _t = 0; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        var frame = (int)(_t * ScreenLook.Fps) % ScreenLook.Frames;
        if (frame == Step) return;
        Step = frame;
        ctx.Screen.SetStep(Id, Step);
    }
}

/// <summary>Low Battery: a laptop warning, and the screen dims a step every few seconds.</summary>
public sealed class LowBatteryEffect : ScreenEffect
{
    public const int Steps = 5;
    private double _t;

    public LowBatteryEffect() : base("low_battery", "Low Battery", 15, ScreenKind.Battery) { }

    public override void ResetActivation() { base.ResetActivation(); Step = 1; _t = 0; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        var step = Math.Min(Steps, 1 + (int)(_t / (DefaultDuration.TotalSeconds / Steps)));
        if (step == Step) return;
        Step = step;
        ctx.Screen.SetStep(Id, Step);
    }
}

public static class ScreenEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new WindowsUpdateEffect(),
        new ScreenEffect("cinema_mode", "Cinema Mode", 20, ScreenKind.Cinema),
        new WeatherEffect("snowstorm", "Snowstorm", ScreenKind.Snow),
        new WeatherEffect("rain", "Rain", ScreenKind.Rain),
        new LowBatteryEffect(),
        new AdBreakEffect(),
        new ScreenEffect("tunnel_vision", "Tunnel Vision", 15, ScreenKind.Tunnel),
        new ScreenEffect("blinding_light", "Blinding Light", 10, ScreenKind.Blinding),
        new ScreenEffect("sleepy", "Sleepy", 15, ScreenKind.Sleepy),
        new ScreenEffect("cracked_screen", "Cracked Screen", 20, ScreenKind.Cracked),
        new ScreenEffect("mud_splats", "Mud Splats", 15, ScreenKind.Mud),
        new PopupAdsEffect(),
        new ScreenEffect("low_health", "Low Health", 15, ScreenKind.LowHealth),
        new ScreenEffect("night_vision", "Night Vision", 15, ScreenKind.NightVision),
    };
}
