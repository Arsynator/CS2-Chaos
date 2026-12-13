using CS2Chaos.Gsi;

namespace CS2Chaos.Effects;

/// <summary>Taps a bound action's key at a re-randomised interval.</summary>
public sealed class BunnyTimeEffect : InputEffectBase, IPerActivation
{
    private readonly RandomInterval _interval = new(0.6, 1.0);

    public BunnyTimeEffect() : base("bunny_time", "Bunny Time", EffectCategory.Force, 15) { }

    protected override IReadOnlyList<string> RequiredActions { get; } = new[] { "+jump" };

    public void ResetActivation() => _interval.Reset();

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_interval.Advance(ctx.Rng, dt)) return;
        var key = ctx.Binds().FirstKeyFor("+jump");
        if (key is not null) HumanTap(ctx, key.Value);
    }
}

/// <summary>Drops the weapon once per activation.</summary>
public sealed class ButterfingersEffect : InputEffectBase, IPerActivation
{
    private bool _done;

    public ButterfingersEffect() : base("butterfingers", "Butterfingers", EffectCategory.Force, 1) { }

    protected override IReadOnlyList<string> RequiredActions { get; } = new[] { "drop" };

    public void ResetActivation() => _done = false;

    public override void Start(EffectContext ctx)
    {
        if (_done) return;
        _done = true;
        var key = ctx.Binds().FirstKeyFor("drop");
        if (key is not null) HumanTap(ctx, key.Value);
    }
}

/// <summary>CS2's fixed weapon slots for utility: <c>slot6</c>-<c>slot10</c> select a grenade type, <c>slot5</c> the bomb.</summary>
public static class WeaponSlots
{
    public const string Bomb = "slot5";

    private static readonly Dictionary<string, string> Grenades = new(StringComparer.OrdinalIgnoreCase)
    {
        ["weapon_hegrenade"] = "slot6",
        ["weapon_flashbang"] = "slot7",
        ["weapon_smokegrenade"] = "slot8",
        ["weapon_decoy"] = "slot9",
        ["weapon_molotov"] = "slot10",
        ["weapon_incgrenade"] = "slot10",
    };

    /// <summary>The slot command that selects this grenade, or null if it is not a known grenade.</summary>
    public static string? ForGrenade(string weaponName) => Grenades.TryGetValue(weaponName, out var s) ? s : null;

    /// <summary>Slot commands of the grenades in <paramref name="g"/>'s inventory, one per slot, in slot order.</summary>
    public static IReadOnlyList<string> GrenadesHeld(GameState g) =>
        g.Weapons.Select(w => ForGrenade(w.Name)).OfType<string>().Distinct()
            .OrderBy(s => int.Parse(s.AsSpan(4), System.Globalization.CultureInfo.InvariantCulture)).ToList();
}

/// <summary>
/// Draws a grenade and throws it through the console: t=0 its slot command (<see cref="WeaponSlots"/>), t=0.9 s <c>+attack</c> (only if
/// GSI shows a grenade in hand; otherwise the effect ends without attacking), t=1.15 s restore (<c>-attack</c>). Paused before the throw → the timeline restarts on resume (re-draws the
/// grenade); paused while attack is held → released and the throw counts as done.
/// </summary>
public sealed partial class YeetEffect : ConsoleEffectBase, IPerActivation
{
    private const int CueUse = 0, CueAttack = 1, CueRelease = 2;
    private readonly CueSequence _cues = new(0, 0.9, 1.15);
    private bool _attackHeld, _thrown;

    public YeetEffect() : base("yeet", "Yeet", EffectCategory.Force, 2) { }

    protected override string? WhyElseUnavailable(EffectContext ctx) => Grenade(ctx.Game()) is null ? "no grenade" : null;

    public void ResetActivation()
    {
        _cues.Reset();
        _attackHeld = _thrown = false;
    }

    /// <summary>The active weapon if it is a grenade, else the first grenade; only grenades with a known slot.</summary>
    internal static string? Grenade(GameState g)
    {
        if (g.ActiveWeapon is { Type: "Grenade" } a && WeaponSlots.ForGrenade(a.Name) is not null) return a.Name;
        return g.Weapons.FirstOrDefault(w => w.Type == "Grenade" && WeaponSlots.ForGrenade(w.Name) is not null)?.Name;
    }

    public override void Start(EffectContext ctx)
    {
        if (_thrown) return;
        _cues.Reset(); // first start, or resume before the throw: (re)draw the grenade first
        Fire(ctx, _cues.Advance(TimeSpan.Zero));
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_thrown) Fire(ctx, _cues.Advance(dt));
    }

    public override void Stop(EffectContext ctx)
    {
        base.Stop(ctx);
        if (_attackHeld) Finish();
    }

    private void Fire(EffectContext ctx, IReadOnlyList<int> cues)
    {
        foreach (var cue in cues)
        {
            switch (cue)
            {
                case CueUse:
                    // The slot command, not "use weapon_x": that did not switch in CS2.
                    if (Grenade(ctx.Game()) is { } nade) ctx.Console.Run(WeaponSlots.ForGrenade(nade)!);
                    else { Finish(); return; }
                    break;
                case CueAttack:
                    // Only with the grenade in hand: if "use" didn't go through, +attack would fire the gun.
                    if (ctx.Game().ActiveWeapon?.Type != "Grenade") { Finish(); return; }
                    ctx.Console.Apply(Id, "+attack", "-attack");
                    _attackHeld = true;
                    break;
                case CueRelease:
                    ctx.Console.Restore(Id);
                    Finish();
                    break;
            }
        }
    }

    private void Finish()
    {
        _attackHeld = false;
        _thrown = true;
        _cues.Finish();
    }
}

/// <summary>
/// Every 0.4-0.8 s switches to a random slot among slot1..slot3 plus the slot of every grenade type in the inventory
/// (GSI), never the same slot twice in a row, via the console.
/// </summary>
public sealed class WeaponRouletteEffect : ConsoleEffectBase, IPerActivation
{
    private static readonly string[] Slots = { "slot1", "slot2", "slot3" };
    private readonly RandomInterval _interval = new(0.4, 0.8);
    private string? _last;

    public WeaponRouletteEffect() : base("weapon_roulette", "Weapon Roulette", EffectCategory.Force, 12) { }

    public void ResetActivation() { _interval.Reset(); _last = null; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_interval.Advance(ctx.Rng, dt)) return;
        // Deliberate (reviewed): never repeat the previous slot, so every pick visibly switches weapons. Keep it.
        var choices = Slots.Concat(WeaponSlots.GrenadesHeld(ctx.Game())).Where(s => s != _last).ToList();
        _last = choices[ctx.Rng.Next(choices.Count)];
        ctx.Console.Run(_last);
    }
}
