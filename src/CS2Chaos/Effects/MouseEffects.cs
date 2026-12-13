namespace CS2Chaos.Effects;

/// <summary>Cvar-based mouse effects (CS2 reads raw input, so the mouse can't be rewritten from outside).</summary>
public static class MouseCvars
{
    /// <summary>m_yaw and m_pitch negated from their originals; null if either original is unknown.</summary>
    public static IReadOnlyDictionary<string, string>? Inverted(EffectContext ctx)
    {
        var yaw = ConsoleMath.Original(ctx.Console, "m_yaw");
        var pitch = ConsoleMath.Original(ctx.Console, "m_pitch");
        if (yaw is null || pitch is null) return null;
        return new Dictionary<string, string>
        {
            ["m_yaw"] = ConsoleMath.FormatTrimmed(-yaw.Value),
            ["m_pitch"] = ConsoleMath.FormatTrimmed(-pitch.Value),
        };
    }

    /// <summary>sensitivity = original × <paramref name="factor"/>, 4 decimals; null if the original is unknown.</summary>
    public static IReadOnlyDictionary<string, string>? ScaledSensitivity(EffectContext ctx, double factor)
    {
        var sens = ConsoleMath.Original(ctx.Console, "sensitivity");
        if (sens is null) return null;
        return new Dictionary<string, string> { ["sensitivity"] = ConsoleMath.Format(sens.Value * factor, 4) };
    }
}

/// <summary>
/// Pushes the mouse with injected moves: velocity x = 260·sin(2.1t) + 90·sin(5.3t), y = 110·sin(1.3t) counts/s
/// (× dt, rounding remainder carried), plus every 1.5-3 s a lurch of 30-80 counts in a random direction. The lurch is
/// a push, not a jump: its speed starts at 2·size/<see cref="JoltSeconds"/> and falls linearly to zero over
/// <see cref="JoltSeconds"/> (the injector further smooths every tick's move over the tick).
/// </summary>
public sealed class DrunkAimEffect : InputEffectBase, IPerActivation
{
    public const double JoltSeconds = 0.35;
    private readonly RandomInterval _jolts = new(1.5, 3.0);
    private double _t, _remX, _remY;
    private double _joltAge = JoltSeconds, _joltPeakX, _joltPeakY;

    public DrunkAimEffect() : base("drunk_aim", "Drunk Aim", EffectCategory.Mouse, 15) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _t = 0; _remX = 0; _remY = 0; _jolts.Reset(); _joltAge = JoltSeconds; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        var s = dt.TotalSeconds;
        _t += s;
        var x = (260 * Math.Sin(2.1 * _t) + 90 * Math.Sin(5.3 * _t)) * s + _remX;
        var y = 110 * Math.Sin(1.3 * _t) * s + _remY;
        if (_jolts.Advance(ctx.Rng, dt))
        {
            var size = RandomBetween(ctx, 30, 80);
            var angle = ctx.Rng.NextDouble() * 2 * Math.PI;
            _joltPeakX = 2 * size / JoltSeconds * Math.Cos(angle);
            _joltPeakY = 2 * size / JoltSeconds * Math.Sin(angle);
            _joltAge = 0;
        }
        if (_joltAge < JoltSeconds)
        {
            // Exact share of the push in [age, age + dt]: integral of peak·(1 - a/T) da.
            double a0 = _joltAge, a1 = Math.Min(JoltSeconds, _joltAge + s);
            double part = (a1 - a0) - (a1 * a1 - a0 * a0) / (2 * JoltSeconds);
            x += _joltPeakX * part;
            y += _joltPeakY * part;
            _joltAge = a1;
        }
        int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
        _remX = x - ix;
        _remY = y - iy;
        if (ix != 0 || iy != 0) ctx.Injector.MoveMouse(ix, iy);
    }
}

public static class InputEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new BlockEffect("no_move", "No Moving", 8, "+forward", "+back", "+left", "+right"),
        new BlockEffect("no_shoot", "No Shooting", 10, "+attack"),
        new BlockEffect("no_scope", "No Scoping", 15, "+attack2"),
        new BlockEffect("no_jump", "No Jumping", 15, "+jump"),
        new BlockEffect("no_crouch", "No Crouching", 15, "+duck"),
        new BlockEffect("no_reload", "No Reloading", 15, "+reload"),
        new BrokenKeyEffect(),
        new BlockEffect("no_switch", "No Weapon Switching", 15,
            Enumerable.Range(1, 11).Select(i => $"slot{i}").Concat(new[] { "lastinv", "invprev", "invnext" }).ToArray()),
        new BunnyTimeEffect(),
        new HeldActionEffect("crouch_lock", "Crouch Lock", 10, "+duck"),
        new ButterfingersEffect(),
        new YeetEffect(),
        new WeaponRouletteEffect(),
        new HeldActionEffect("w_stuck", "W Key Stuck", 8, "+forward"),
        new CvarEffect("inverted_mouse", "Inverted Mouse", EffectCategory.Mouse, 15, MouseCvars.Inverted),
        new DrunkAimEffect(),
        new CvarEffect("turbo_sens", "Turbo Sens", EffectCategory.Mouse, 15, ctx => MouseCvars.ScaledSensitivity(ctx, 3)),
        new CvarEffect("sloth_sens", "Sloth Sens", EffectCategory.Mouse, 15, ctx => MouseCvars.ScaledSensitivity(ctx, 1.0 / 3)),
    }.Concat(ChaosEffects.All());
}
