using CS2Chaos.Binds;
using CS2Chaos.Console;
using CS2Chaos.Gsi;

namespace CS2Chaos.Effects;

// New console-driven and mouse-driven chaos effects (Task 15b). Every console call uses the effect Id as owner and
// every Run text is a constant or built from a fixed list: no chat or user input ever reaches the console.

/// <summary>
/// Mystery Buy: the case opens on the overlay the moment chat decides it (rarity rolled with Valve's odds, a weapon of
/// that tier for the team as the prize). The weapon is bought as soon as the streamer is alive in freezetime (right
/// away if the case lands in this one, else at the next round start), and every key that opens the buy menu or buys
/// is unbound for the rest of that freezetime so the prize can't be swapped. The buy goes out
/// <see cref="FirstBuyDelay"/> into freezetime and GSI must show the weapon after it; otherwise it tries again, the
/// last time with another weapon of the rarity, then says on the overlay that it couldn't. Ends when that freezetime
/// does; the duration is only a cap on the time spent in freezetime.
/// </summary>
public sealed class MysteryBuyEffect : ConsoleEffectBase, IPerActivation, IDecidedEffect, IEffectNote, IEffect
{
    /// <summary>(buy name, display name, rarity, team: "T", "CT" or null for both).</summary>
    private static readonly (string Buy, string Label, CaseRarity Rarity, string? Team)[] Weapons =
    {
        ("nova", "Nova", CaseRarity.Blue, null), ("xm1014", "XM1014", CaseRarity.Blue, null),
        ("sawedoff", "Sawed-Off", CaseRarity.Blue, "T"), ("mag7", "MAG-7", CaseRarity.Blue, "CT"),
        ("mac10", "MAC-10", CaseRarity.Blue, "T"), ("mp9", "MP9", CaseRarity.Blue, "CT"),
        ("bizon", "PP-Bizon", CaseRarity.Blue, null), ("ump45", "UMP-45", CaseRarity.Blue, null),
        ("mp7", "MP7", CaseRarity.Purple, null), ("p90", "P90", CaseRarity.Purple, null),
        ("galilar", "Galil AR", CaseRarity.Purple, "T"), ("famas", "FAMAS", CaseRarity.Purple, "CT"),
        ("ssg08", "SSG 08", CaseRarity.Purple, null),
        ("sg556", "SG 553", CaseRarity.Pink, "T"), ("aug", "AUG", CaseRarity.Pink, "CT"),
        ("negev", "Negev", CaseRarity.Pink, null), ("m249", "M249", CaseRarity.Pink, null),
        ("ak47", "AK-47", CaseRarity.Red, "T"), ("m4a1", "M4A4", CaseRarity.Red, "CT"), ("m4a1_silencer", "M4A1-S", CaseRarity.Red, "CT"),
        ("awp", "AWP", CaseRarity.Gold, null),
    };

    /// <summary>Bind statements that open the buy menu or buy something.</summary>
    private static readonly string[] BuyCommands = { "buymenu", "autobuy", "rebuy", "buy" };

    private readonly CaseSpin _spin = new();
    private List<(string Buy, string Label, CaseRarity Rarity)>? _reel;
    private bool _running, _bought, _sawFreezetime;

    /// <summary>Chat Picks the Gun: the case always lands on this weapon (null: a random prize).</summary>
    private readonly string? _fixedBuy;

    public MysteryBuyEffect() : base("mystery_buy", "Mystery Buy", EffectCategory.Force, 30) { }

    /// <summary>A buy of one weapon, for Chat Picks the Gun's vote (hidden from the panel and normal votes).</summary>
    public MysteryBuyEffect(string buy, string label) : base("gun_" + buy, "Buy " + label, EffectCategory.Force, 30) => _fixedBuy = buy;

    public bool Hidden => _fixedBuy is not null;

    public EffectPhase Phase => EffectPhase.BuyTime;

    public void ResetActivation()
    {
        _spin.Reset();
        _reel = null;
        _running = _bought = _sawFreezetime = _buying = false;
        _attempts = 0;
        _trying = null;
        _before = null;
        Note = null;
    }

    private bool _buying;
    private int _attempts;
    private double _wait;
    private string? _trying;
    private HashSet<string>? _before;

    /// <summary>The team's weapons of a rarity; for an unknown team only those both teams can buy.</summary>
    public static IReadOnlyList<(string Buy, string Label, CaseRarity Rarity)> Tier(string? team, CaseRarity rarity) =>
        Weapons.Where(w => w.Rarity == rarity && (w.Team is null || w.Team == team))
            .Select(w => (w.Buy, w.Label, w.Rarity)).ToList();

    internal static IReadOnlyList<string> ListFor(string? team) =>
        Weapons.Where(w => w.Team is null || w.Team == team).Select(w => w.Buy).ToList();

    private static (string, string, CaseRarity) Pick(EffectContext ctx, string? team, CaseRarity rarity)
    {
        // An unknown team has no red (team rifles only): the next rarity down that it can buy.
        var tier = Tier(team, rarity);
        for (var r = rarity; tier.Count == 0 && r > CaseRarity.Blue; ) tier = Tier(team, --r);
        return tier[ctx.Rng.Next(tier.Count)];
    }

    /// <summary>Keys whose bind opens the buy menu or buys (any statement of a compound bind).</summary>
    public static IReadOnlyList<string> BuyKeys(EffectContext ctx) =>
        ctx.Binds().RawBindings
            .Where(kv => kv.Value.Split(';').Select(st => st.Trim().Split(' ', 2)[0].Trim('"').ToLowerInvariant())
                .Any(cmd => BuyCommands.Contains(cmd)))
            .Select(kv => kv.Key).ToList();

    public void Decided(EffectContext ctx)
    {
        if (_reel is not null) return;
        var team = ctx.Game().Team;
        var prize = Weapons.FirstOrDefault(x => x.Buy == _fixedBuy) is { Buy: not null } f ? (f.Buy, f.Label, f.Rarity) : Pick(ctx, team, CaseOdds.Roll(ctx.Rng));
        _reel = CaseReel.Build(ctx.Rng, prize, r => Pick(ctx, team, r));
        _spin.Begin();
        var w = _reel[CaseReel.Distance];
        ctx.Case.Show(new CaseView(Id, _fixedBuy is null ? "Mystery Buy" : "Chat's gun", _reel.Select(i => new CaseItem(i.Label, i.Rarity)).ToList(), w.Rarity, w.Label));
        ctx.Case.Pin(Id, WaitingNote); // the prize stays on the overlay until it is bought
        ctx.Sounds.Play(CaseReel.SpinSound);
    }

    public const string WaitingNote = "Buying at round start";
    public const string BoughtNote = "Bought";

    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (_reel is null || !_spin.Advance(dt).LandedNow) return;
        ctx.Sounds.Play(CaseReel.RevealSound(_reel[CaseReel.Distance].Rarity));
        if (_running) Buy();
    }

    /// <summary>Seconds into freezetime before the first buy: right at the round start CS2 drops it.</summary>
    public const double FirstBuyDelay = 1.0;
    /// <summary>Seconds after a buy before GSI must show the weapon.</summary>
    public const double CheckDelay = 1.0;
    /// <summary>Tries: the prize twice, then another weapon of its rarity (the prize may not be in the loadout).</summary>
    public const int MaxAttempts = 3;
    public const string FailedNote = "Couldn't buy it (not enough money?)";

    /// <summary>Bought, and the freezetime it was bought in is over (or the streamer died / the round moved on).</summary>
    public bool Finished(EffectContext ctx)
    {
        if (!_bought) return false;
        if (ctx.Game().RoundPhase == "freezetime") { _sawFreezetime = true; return false; }
        return _sawFreezetime || !_running;
    }

    public override void Start(EffectContext ctx)
    {
        Decided(ctx); // no-op when the engine already rolled it
        _running = true;
        if (ctx.Game().RoundPhase == "freezetime") _sawFreezetime = true;
        var block = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in BuyKeys(ctx)) block[key] = null;
        if (block.Count > 0) ctx.Console.SetBinds(Id, block);
        _buying = false; // a new freezetime: the tries start over
        if (_spin.Landed) Buy();
    }

    private void Buy()
    {
        if (_bought || _reel is null || _buying) return;
        _buying = true;
        _attempts = 0;
        _trying = null;
        _wait = FirstBuyDelay;
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_buying || _bought) return;
        _wait -= dt.TotalSeconds;
        if (_wait > 1e-9) return;
        var g = ctx.Game();
        if (_trying is not null)
        {
            if (Got(g)) { Done(ctx, BoughtNote); return; }
            if (_attempts >= MaxAttempts) { Done(ctx, FailedNote); return; }
        }
        var w = _reel![CaseReel.Distance];
        // Team swapped since the roll (halftime): the same rarity for the new side.
        var team = g.Team;
        var buy = Tier(team, w.Rarity).Any(t => t.Buy == w.Buy) ? w.Buy : Pick(ctx, team, w.Rarity).Item1;
        if (_attempts == MaxAttempts - 1 && Tier(team, w.Rarity).Where(t => t.Buy != buy).ToList() is { Count: > 0 } others)
            buy = others[ctx.Rng.Next(others.Count)].Buy;
        _before = g.Weapons.Select(x => x.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _trying = buy;
        _attempts++;
        _wait = CheckDelay;
        ctx.Console.Run("buy " + buy);
    }

    /// <summary>The weapon tried, or any weapon that wasn't there before the buy (loadout variants: MP5 for MP7).</summary>
    private bool Got(GameState g) =>
        g.Weapons.Any(x => x.Name.Equals("weapon_" + _trying, StringComparison.OrdinalIgnoreCase) || !_before!.Contains(x.Name));

    private void Done(EffectContext ctx, string note)
    {
        _bought = true;
        _buying = false;
        Note = note;
        ctx.Case.Unpin(Id, note);
    }

    public string? Note { get; private set; }

    public override void Stop(EffectContext ctx)
    {
        _running = false;
        base.Stop(ctx);
    }
}

/// <summary>
/// Sens Roulette as a CS2 case opening on the overlay: the prize is a sensitivity multiplier (rarer = wilder, rolled
/// with Valve's odds); the sensitivity stays normal while the reel spins and becomes original × multiplier when it
/// lands, for the rest of the effect. A pause before the landing restarts the spin; after it, a resume re-applies the
/// prize silently. Always from the journaled original, never a default: nothing is set when it is unknown.
/// </summary>
public sealed class SensRouletteEffect : ConsoleEffectBase, IPerActivation
{
    private static readonly IReadOnlyDictionary<CaseRarity, double[]> Factors = new Dictionary<CaseRarity, double[]>
    {
        [CaseRarity.Blue] = new[] { 0.6, 0.75, 1.3, 1.5 },
        [CaseRarity.Purple] = new[] { 0.4, 0.5, 1.75, 2.0 },
        [CaseRarity.Pink] = new[] { 0.33, 2.5 },
        [CaseRarity.Red] = new[] { 0.25, 3.0 },
        [CaseRarity.Gold] = new[] { 0.15, 4.0 },
    };

    private readonly CaseSpin _spin = new();
    private List<(double Factor, CaseRarity Rarity)>? _reel;

    public SensRouletteEffect() : base("sens_roulette", "Sens Roulette", EffectCategory.Mouse, 20) { }

    public void ResetActivation()
    {
        _spin.Reset();
        _reel = null;
    }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        ConsoleMath.Original(ctx.Console, "sensitivity") is null ? SensitivityUnknownReason : null;

    internal static string Label(double f) => "×" + f.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static (double, CaseRarity) Pick(EffectContext ctx, CaseRarity r)
    {
        var list = Factors[r];
        return (list[ctx.Rng.Next(list.Length)], r);
    }

    public override void Start(EffectContext ctx)
    {
        if (_spin.Landed) { Apply(ctx); return; } // resumed after the landing: the prize again, silently
        _reel ??= CaseReel.Build(ctx.Rng, Pick(ctx, CaseOdds.Roll(ctx.Rng)), r => Pick(ctx, r));
        _spin.Begin();
        var w = _reel[CaseReel.Distance];
        ctx.Case.Show(new CaseView(Id, "Sens Roulette", _reel.Select(i => new CaseItem(Label(i.Factor), i.Rarity)).ToList(),
            w.Rarity, "Sensitivity " + Label(w.Factor)));
        ctx.Sounds.Play(CaseReel.SpinSound);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_reel is null || !_spin.Advance(dt).LandedNow) return;
        ctx.Sounds.Play(CaseReel.RevealSound(_reel[CaseReel.Distance].Rarity));
        Apply(ctx);
    }

    private void Apply(EffectContext ctx)
    {
        if (_reel is not null && MouseCvars.ScaledSensitivity(ctx, _reel[CaseReel.Distance].Factor) is { } v)
            ctx.Console.SetCvars(Id, v);
    }

    public override void Stop(EffectContext ctx)
    {
        if (_spin.Spinning) { _spin.Interrupt(); ctx.Case.Clear(Id); }
        base.Stop(ctx);
    }
}

/// <summary>Swaps what MOUSE1 and MOUSE2 do (an unbound original swaps in as an unbind).</summary>
public sealed class MouseSwapEffect : ConsoleEffectBase
{
    public MouseSwapEffect() : base("mouse_swap", "Mouse Swap", EffectCategory.Force, 12) { }

    private static string? Bound(EffectContext ctx, string key)
    {
        var raw = ctx.Console.OriginalBind(key);
        return string.IsNullOrWhiteSpace(raw) || raw.Trim().Equals("<unbound>", StringComparison.OrdinalIgnoreCase) ? null : raw;
    }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        Bound(ctx, "MOUSE1") is null && Bound(ctx, "MOUSE2") is null ? "mouse buttons are not bound" : null;

    public override void Start(EffectContext ctx)
    {
        var m1 = Bound(ctx, "MOUSE1");
        var m2 = Bound(ctx, "MOUSE2");
        if (m1 is null && m2 is null) return;
        var held = HoldActionsOf(ctx, new[] { "MOUSE1", "MOUSE2" });
        ctx.Console.SetBinds(Id, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["MOUSE1"] = m2,
            ["MOUSE2"] = m1,
        });
        ReleaseHoldActions(ctx, held);
    }
}

/// <summary>
/// Keys bound to +forward/+back and +left/+right get the opposite action. In a compound bind only the movement
/// statement changes and the rest stays as it was ("+forward; colorchange" → "+back; colorchange").
/// </summary>
public sealed class ReverseControlsEffect : ConsoleEffectBase
{
    public static readonly (string Action, string Opposite)[] AllPairs =
    {
        ("+forward", "+back"), ("+back", "+forward"), ("+left", "+right"), ("+right", "+left"),
    };

    /// <summary>Moonwalk: only forward and back trade places.</summary>
    public static readonly (string Action, string Opposite)[] ForwardBack = { ("+forward", "+back"), ("+back", "+forward") };

    private readonly (string Action, string Opposite)[] _pairs;

    /// <summary>The bind with every movement statement swapped for its opposite; null if it has none.</summary>
    public static string? Swapped(string raw) => Swapped(raw, AllPairs);

    public static string? Swapped(string raw, (string Action, string Opposite)[] pairs)
    {
        bool changed = false;
        var parts = raw.Split(';').Select(part =>
        {
            var t = part.Trim();
            foreach (var (action, opposite) in pairs)
                if (t.Equals(action, StringComparison.OrdinalIgnoreCase)) { changed = true; return opposite; }
            return t;
        }).Where(t => t.Length > 0).ToList();
        return changed ? string.Join("; ", parts) : null;
    }

    public ReverseControlsEffect() : this("reverse_controls", "Reverse Controls", 10, AllPairs) { }

    public ReverseControlsEffect(string id, string name, double seconds, (string Action, string Opposite)[] pairs)
        : base(id, name, EffectCategory.Force, seconds) => _pairs = pairs;

    private Dictionary<string, string?>? Reversed(EffectContext ctx)
    {
        var map = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var names = ctx.Binds().KeyNamesByAction;
        foreach (var (action, _) in _pairs)
        {
            if (!names.TryGetValue(action, out var keys)) continue;
            foreach (var key in keys)
            {
                // The journal-aware original: the bind file may already show our swapped value.
                var raw = ctx.Console.OriginalBind(key)?.Trim();
                if (raw is null || !BindKeys.ActionsOf(raw).Contains(action, StringComparer.OrdinalIgnoreCase)) continue;
                if (Swapped(raw, _pairs) is { } swapped) map[key] = swapped;
            }
        }
        return map.Count > 0 ? map : null;
    }

    protected override string? WhyElseUnavailable(EffectContext ctx) => Reversed(ctx) is null ? "movement keys are not bound" : null;

    public override void Start(EffectContext ctx)
    {
        if (Reversed(ctx) is not { } map) return;
        var held = HoldActionsOf(ctx, map.Keys);
        ctx.Console.SetBinds(Id, map);
        ReleaseHoldActions(ctx, held); // a held W must not keep +forward after it became +back
    }
}

/// <summary>Every 0.4 s: if the active weapon is not of <c>wantedType</c>, selects <c>slot</c>.</summary>
public sealed class WeaponLockEffect : ConsoleEffectBase, IPerActivation
{
    private readonly RandomInterval _interval = new(0.4, 0.4);
    private readonly string _type, _slot;
    private readonly string? _missingReason;

    public WeaponLockEffect(string id, string name, string wantedType, string slot, string? missingReason)
        : base(id, name, EffectCategory.Force, 12)
    {
        _type = wantedType;
        _slot = slot;
        _missingReason = missingReason;
    }

    public void ResetActivation() => _interval.Reset();

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        _missingReason is not null && !ctx.Game().Weapons.Any(w => w.Type == _type) ? _missingReason : null;

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_interval.Advance(ctx.Rng, dt)) return;
        var g = ctx.Game();
        if (!g.IsSelfAlive || g.ActiveWeapon is null) return; // dead, spectating or unknown: no slot commands
        if (g.ActiveWeapon.Type != _type) ctx.Console.Run(_slot);
    }
}

/// <summary>Three full 360-degree spins, one every 2 s, each over 0.5 s, by injected mouse movement.</summary>
public sealed class SpinCycleEffect : InputEffectBase, IPerActivation
{
    private const double Period = 2, SpinTime = 0.5;
    private const int Spins = 3;
    private double _t, _rem, _counts = double.NaN;

    public SpinCycleEffect() : base("spin_cycle", "Spin Cycle", EffectCategory.Mouse, 6) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _t = 0; _rem = 0; }

    public override void Start(EffectContext ctx) => _counts = ConsoleMath.CountsForDegrees(ctx.Console, 360);

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (double.IsNaN(_counts)) Start(ctx);
        var t0 = _t;
        _t += dt.TotalSeconds;
        double spinning = 0; // seconds of spin inside this tick
        for (int i = 0; i < Spins; i++)
        {
            double start = i * Period, end = start + SpinTime;
            spinning += Math.Max(0, Math.Min(_t, end) - Math.Max(t0, start));
        }
        if (spinning <= 0) return;
        var x = _counts * spinning / SpinTime + _rem;
        var ix = (int)Math.Round(x);
        _rem = x - ix;
        if (ix != 0) ctx.Injector.MoveMouse(ix, 0);
    }
}

/// <summary>Pulls the view down at 70 degrees per second.</summary>
public sealed class FloorGazerEffect : InputEffectBase, IPerActivation
{
    private double _rem, _counts = double.NaN;

    public FloorGazerEffect() : base("floor_gazer", "Floor Gazer", EffectCategory.Mouse, 6) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() => _rem = 0;

    public override void Start(EffectContext ctx) => _counts = ConsoleMath.CountsForDegrees(ctx.Console, 70, pitch: true);

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (double.IsNaN(_counts)) Start(ctx);
        var y = _counts * dt.TotalSeconds + _rem;
        var iy = (int)Math.Round(y);
        _rem = y - iy;
        if (iy != 0) ctx.Injector.MoveMouse(0, iy);
    }
}

/// <summary>Each tick a random jitter of up to 1.5 degrees per axis, symmetric around zero (remainder carried).</summary>
public sealed class ShakyHandsEffect : InputEffectBase, IPerActivation
{
    private double _remX, _remY, _maxX = double.NaN, _maxY;

    public ShakyHandsEffect() : base("shaky_hands", "Shaky Hands", EffectCategory.Mouse, 12) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _remX = 0; _remY = 0; }

    public override void Start(EffectContext ctx)
    {
        _maxX = ConsoleMath.CountsForDegrees(ctx.Console, 1.5);
        _maxY = ConsoleMath.CountsForDegrees(ctx.Console, 1.5, pitch: true);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (double.IsNaN(_maxX)) Start(ctx);
        var x = (ctx.Rng.NextDouble() * 2 - 1) * _maxX + _remX;
        var y = (ctx.Rng.NextDouble() * 2 - 1) * _maxY + _remY;
        int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
        _remX = x - ix;
        _remY = y - iy;
        if (ix != 0 || iy != 0) ctx.Injector.MoveMouse(ix, iy);
    }
}

/// <summary>
/// Presses and releases an action repeatedly through the console. One journaled <c>Apply(Id, "-x", "-x")</c> at Start (so
/// the release is always restored); each press is <c>Run("+x")</c> and its release <c>Run("-x")</c> after the hold time,
/// all timed from Tick. Stop = <c>Restore(Id)</c>, which also releases a press still held.
/// </summary>
public sealed class SpamEffect : ConsoleEffectBase, IPerActivation
{
    private readonly RandomInterval _interval;
    private readonly string _press, _release;
    private readonly double _holdMin, _holdMax;
    private double _holdLeft;

    /// <param name="action">Action name without the sign, e.g. "duck".</param>
    public SpamEffect(string id, string name, string action, double minInterval, double maxInterval, double holdMinSeconds, double holdMaxSeconds)
        : base(id, name, EffectCategory.Force, 10)
    {
        _press = "+" + action;
        _release = "-" + action;
        _interval = new RandomInterval(minInterval, maxInterval);
        _holdMin = holdMinSeconds;
        _holdMax = holdMaxSeconds;
    }

    public void ResetActivation() { _interval.Reset(); _holdLeft = 0; }

    public override void Start(EffectContext ctx)
    {
        _holdLeft = 0; // a press cut off by a pause was released by the restore
        ctx.Console.Apply(Id, _release, _release);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_holdLeft > 0)
        {
            _holdLeft -= dt.TotalSeconds;
            if (_holdLeft <= 0)
            {
                _holdLeft = 0;
                ctx.Console.Run(_release);
            }
        }
        if (_interval.Advance(ctx.Rng, dt) && _holdLeft <= 0)
        {
            ctx.Console.Run(_press);
            _holdLeft = _holdMin + ctx.Rng.NextDouble() * (_holdMax - _holdMin);
        }
    }

    public override void Stop(EffectContext ctx)
    {
        // If the Start apply was not journaled, Restore sends nothing: release a held press explicitly.
        if (_holdLeft > 0) ctx.Console.Run(_release);
        _holdLeft = 0;
        base.Stop(ctx);
    }
}

/// <summary>Selects the bomb and drops it 0.4 s later (once per activation; a pause before the drop re-selects it).</summary>
public sealed class DropBombEffect : ConsoleEffectBase, IPerActivation
{
    private const string Bomb = "weapon_c4"; // GSI name; selected with WeaponSlots.Bomb
    private readonly CueSequence _cues = new(0, 0.4);
    private bool _done;

    public DropBombEffect() : base("drop_bomb", "Drop the Bomb", EffectCategory.Force, 1) { }

    public void ResetActivation()
    {
        _cues.Reset();
        _done = false;
    }

    private static bool HasBomb(EffectContext ctx) => ctx.Game().Weapons.Any(w => w.Name == Bomb);

    protected override string? WhyElseUnavailable(EffectContext ctx) => HasBomb(ctx) ? null : "no bomb";

    public override void Start(EffectContext ctx)
    {
        if (_done) return;
        _cues.Reset();
        Fire(ctx, _cues.Advance(TimeSpan.Zero));
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (!_done) Fire(ctx, _cues.Advance(dt));
    }

    private void Fire(EffectContext ctx, IReadOnlyList<int> cues)
    {
        foreach (var cue in cues)
        {
            // Never `drop` when the bomb is gone: it would throw away whatever else is in hand.
            if (!HasBomb(ctx)) { Finish(); return; }
            if (cue == 0) ctx.Console.Run(WeaponSlots.Bomb);
            else
            {
                // Drop only while the bomb is really in hand, never whatever else is.
                if (ctx.Game().ActiveWeapon?.Name == Bomb) ctx.Console.Run("drop");
                Finish();
            }
        }
    }

    private void Finish()
    {
        _done = true;
        _cues.Finish();
    }
}

/// <summary>Says one constant, harmless line in team chat. One-shot, off by default.</summary>
public sealed class TeamChatEffect : ConsoleEffectBase, IPerActivation, IEffect
{
    // Constant text only (no quotes, no semicolons): chat/user input never reaches the console.
    private static readonly string[] Lines =
    {
        "i have a good feeling about this round",
        "trust me i got this",
        "whoever dies first buys pizza",
        "i think they are all on the other site",
        "nice weather today",
    };

    private bool _done;

    public TeamChatEffect() : base("team_chat", "Team Chat Message", EffectCategory.Force, 0) { }

    public bool EnabledByDefault => false;

    public void ResetActivation() => _done = false;

    public override void Start(EffectContext ctx)
    {
        if (_done) return;
        _done = true;
        ctx.Console.Run("say_team " + Lines[ctx.Rng.Next(Lines.Length)]);
    }
}

/// <summary>Every 1.5 s one radio command from a fixed list. Off by default.</summary>
public sealed class RadioSpamEffect : ConsoleEffectBase, IPerActivation, IEffect
{
    private static readonly string[] Commands = { "cheer", "compliment", "thanks", "needbackup" };
    private readonly RandomInterval _interval = new(1.5, 1.5);

    public RadioSpamEffect() : base("radio_spam", "Radio Spam", EffectCategory.Force, 6) { }

    public bool EnabledByDefault => false;

    public void ResetActivation() => _interval.Reset();

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_interval.Advance(ctx.Rng, dt)) ctx.Console.Run(Commands[ctx.Rng.Next(Commands.Length)]);
    }
}

/// <summary>Left-handed viewmodel cvar (never the toggling <c>switchhands</c>, whose restore could be dropped).</summary>
public static class HandCvars
{
    /// <summary>cl_prefer_lefthanded = the opposite of the original, in the original's style ("1"/"0" or "true"/"false"); null if unknown.</summary>
    public static IReadOnlyDictionary<string, string>? Flipped(EffectContext ctx)
    {
        var flipped = ctx.Console.OriginalCvar("cl_prefer_lefthanded")?.Trim() switch
        {
            "0" => "1",
            "1" => "0",
            { } s when s.Equals("true", StringComparison.OrdinalIgnoreCase) => "false",
            { } s when s.Equals("false", StringComparison.OrdinalIgnoreCase) => "true",
            _ => null,
        };
        return flipped is null ? null : new Dictionary<string, string> { ["cl_prefer_lefthanded"] = flipped };
    }
}

/// <summary>
/// Flips the viewmodel hand. The cvar alone did nothing visible in CS2 (it seems to apply on the next weapon draw), so
/// the hand is also switched at once with the explicit <c>switchhandsleft</c> / <c>switchhandsright</c> commands
/// (idempotent, unlike the toggling <c>switchhands</c>), journaled with the opposite command as its restore. Restore
/// order: the cvar first, then the switch back.
/// </summary>
public sealed class LeftHandedEffect : CvarEffect
{
    public LeftHandedEffect() : base("left_handed", "Left-Handed", EffectCategory.Force, 20, HandCvars.Flipped, "hand setting unknown") { }

    public override void Start(EffectContext ctx)
    {
        var flipped = HandCvars.Flipped(ctx);
        if (flipped is null) return;
        ctx.Console.SetCvars(Id, flipped);
        var v = flipped["cl_prefer_lefthanded"];
        bool toLeft = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
        ctx.Console.Apply(Id, toLeft ? "switchhandsleft" : "switchhandsright", toLeft ? "switchhandsright" : "switchhandsleft");
    }
}

/// <summary>
/// Cursed Crosshair (id "huge_crosshair", kept so saved settings carry over) as a CS2 case opening in the crosshair
/// itself: every reel item is a cursed crosshair (fullscreen lines, a giant blob, bars far from the centre, a fat
/// cross, a ghost, a crosshair that flies apart when moving, a huge box or circle, an upside-down T) in its rarity's
/// colour (Valve's odds), and the crosshair flicks to each item as it passes the marker, with the rolling sound. The
/// winner lands with its rarity's reveal sound and stays for the rest of the effect; rarer = more extreme, and red
/// and gold also shrink cl_crosshair_screen_height so everything is scaled up several times. Uses CS2's pixel
/// cvars (cl_crosshair_length / _gap / _thickness, styles 0-9, cl_crosshaircolor_a; September 2026 update).
/// Crosshair changes are at most one per <see cref="MinChange"/> (the console's press rate);
/// the landing always applies. Only cvars whose original is known are ever set (each restores exactly).
/// </summary>
public sealed class CursedCrosshairEffect : ConsoleEffectBase, IPerActivation
{
    public const string UnknownReason = "crosshair settings unknown";
    public const double MinChange = 0.12;
    private static readonly string[] Shape = { "cl_crosshairstyle", "cl_crosshair_length" };

    /// <summary>The cursed looks a reel item can have.</summary>
    public enum Look { Fullscreen, Blob, FarAway, FatCross, Ghost, FliesApart, BigBox, UpsideDownT }

    private readonly CaseSpin _spin = new();
    private List<Dictionary<string, string>>? _reel;
    private double _sinceChange;

    public CursedCrosshairEffect() : base("huge_crosshair", "Cursed Crosshair", EffectCategory.Force, 20) { }

    public void ResetActivation()
    {
        _spin.Reset();
        _reel = null;
    }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        Shape.Any(n => ctx.Console.OriginalCvar(n) is not null) ? null : UnknownReason;

    public override void Start(EffectContext ctx)
    {
        if (_spin.Landed) { Show(ctx, CaseReel.Distance); return; } // resumed after the landing: the prize, silently
        _reel ??= CaseReel.Build(ctx.Rng, Random(ctx, CaseOdds.Roll(ctx.Rng)), r => Random(ctx, r));
        _spin.Begin();
        ctx.Sounds.Play(CaseReel.SpinSound);
        Show(ctx, 0);
        _sinceChange = 0;
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_reel is null) return;
        var (passed, landed) = _spin.Advance(dt);
        _sinceChange += dt.TotalSeconds;
        if (landed)
        {
            Show(ctx, CaseReel.Distance);
            ctx.Sounds.Play(CaseReel.RevealSound(RarityOf(_reel[CaseReel.Distance])));
            return;
        }
        if (passed.Count > 0 && _sinceChange >= MinChange)
        {
            Show(ctx, passed[^1]);
            _sinceChange = 0;
        }
    }

    public override void Stop(EffectContext ctx)
    {
        _spin.Interrupt();
        base.Stop(ctx);
    }

    private void Show(EffectContext ctx, int index)
    {
        if (_reel is { } reel && reel[index].Count > 2)
            ctx.Console.SetCvars(Id, reel[index].Where(p => !p.Key.StartsWith('#')).ToDictionary(p => p.Key, p => p.Value));
    }

    /// <summary>Marker entry (never sent): the item's rarity.</summary>
    private const string RarityKey = "#rarity";

    internal static CaseRarity RarityOf(IReadOnlyDictionary<string, string> item) => Enum.Parse<CaseRarity>(item[RarityKey]);

    /// <summary>One random cursed crosshair of <paramref name="rarity"/>, limited to cvars with a known original.</summary>
    public static Dictionary<string, string> Random(EffectContext ctx, CaseRarity rarity) =>
        Make(ctx, rarity, (Look)ctx.Rng.Next(Enum.GetValues<Look>().Length));

    /// <summary>
    /// A full crosshair (every shape, colour and dynamic cvar, so nothing from the previous item lingers) in the
    /// rarity's colour, shaped as <paramref name="look"/>; k = 0 (blue) .. 4 (gold) scales it up.
    /// </summary>
    public static Dictionary<string, string> Make(EffectContext ctx, CaseRarity rarity, Look look)
    {
        var rng = ctx.Rng;
        int k = (int)rarity;
        static string I(double v) => ((int)Math.Round(v)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        int R(int lo, int hi) => rng.Next(lo, hi + 1);
        var (r, g, b) = CaseOdds.Color(rarity);

        // A plain static cross in the rarity colour, then the look on top.
        int style = 4, length = 20, gap = 4, alpha = 255, outline = 1, splitdist = 3, spread = 255;
        double thickness = 2, inner = 0, outer = 1, splitratio = 1;
        bool dot = false, t = false, recoil = false;
        var (or, og, ob) = (0, 0, 0);
        switch (look)
        {
            case Look.Fullscreen: // lines across the whole screen
                (length, gap, thickness) = (255, 0, 1 + k);
                break;
            case Look.Blob: // a huge square dot
                (style, dot, length, gap, thickness) = (4, true, 0, 0, Math.Min(32, 14 + 5 * k));
                break;
            case Look.FarAway: // four little bars nowhere near where you aim
                (length, thickness, gap) = (R(4, 10), 2 + k, R(90, 160) + 120 * k);
                break;
            case Look.FatCross: // a giant plus sign over the target
                (length, gap, thickness) = (R(40, 70) + 35 * k, 0, Math.Min(32, 10 + 5 * k));
                break;
            case Look.Ghost: // big but barely visible
                (length, gap, thickness, alpha, outline) = (R(60, 120) + 30 * k, R(0, 30), 4 + 2 * k, R(18, 45), 0);
                break;
            case Look.FliesApart: // dynamic, splits wide when moving or shooting, follows the recoil
                (style, length, gap, thickness) = (rng.Next(2) == 0 ? 0 : 7, R(15, 30) + 10 * k, R(8, 20) + 10 * k, 2 + k);
                (spread, splitdist, inner, outer, splitratio, recoil) = (255, 127, 1, 1, 0, true);
                break;
            case Look.BigBox: // a huge square, quad or circle around the screen centre
                style = new[] { 3, 8, 9 }[rng.Next(3)];
                (length, gap, thickness) = (R(40, 80) + 30 * k, R(30, 60) + 40 * k, 2 + k);
                break;
            case Look.UpsideDownT: // long T with no top bar, far apart
                (t, length, gap, thickness) = (true, R(80, 140) + 25 * k, R(20, 50) + 25 * k, 3 + k);
                break;
        }
        if (k >= 2) (or, og, ob) = (255 - r, 255 - g, 255 - b); // pink and up: clashing outline
        if (k >= 2 && outline == 1) outline = rng.Next(2) == 0 ? 1 : 2;

        var want = new Dictionary<string, string>
        {
            ["cl_crosshairstyle"] = I(style),
            ["cl_crosshair_length"] = I(Math.Clamp(length, 0, 255)),
            ["cl_crosshair_gap"] = I(Math.Clamp(gap, -3840, 3840)),
            ["cl_crosshair_thickness"] = I(Math.Clamp(thickness, 1, 32)),
            ["cl_crosshaircolor_r"] = I(r),
            ["cl_crosshaircolor_g"] = I(g),
            ["cl_crosshaircolor_b"] = I(b),
            ["cl_crosshaircolor_a"] = I(alpha),
            ["cl_crosshair_drawoutline"] = I(outline),
            ["cl_crosshairoutline_r"] = I(or),
            ["cl_crosshairoutline_g"] = I(og),
            ["cl_crosshairoutline_b"] = I(ob),
            ["cl_crosshairoutline_a"] = "255",
            ["cl_crosshair_dynamic_spread_limit"] = I(spread),
            ["cl_crosshair_dynamic_splitdist"] = I(splitdist),
            ["cl_crosshair_dynamic_splitalpha_innermod"] = ConsoleMath.Format(inner, 1),
            ["cl_crosshair_dynamic_splitalpha_outermod"] = ConsoleMath.Format(outer, 1),
            ["cl_crosshair_dynamic_maxdist_splitratio"] = ConsoleMath.Format(splitratio, 1),
        };
        // Red and gold: CS2 scales the crosshair by (screen height / this), so a small value blows everything up.
        if (ctx.Console.OriginalCvar("cl_crosshair_screen_height") is { } sh &&
            int.TryParse(sh, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var height))
            want["cl_crosshair_screen_height"] = I(k switch { 3 => Math.Max(240, height / 2), 4 => Math.Max(240, height / 3), _ => height });

        var result = new Dictionary<string, string> { [RarityKey] = rarity.ToString(), [LookKey] = look.ToString() };
        foreach (var (name, value) in want)
            if (ctx.Console.OriginalCvar(name) is not null) result[name] = value;
        foreach (var (name, on) in new[] { ("cl_crosshairdot", dot), ("cl_crosshair_t", t), ("cl_crosshair_recoil", recoil) })
            if (ctx.Console.OriginalCvar(name) is { } orig && BoolLike(orig, on) is { } v) result[name] = v;
        return result;
    }

    /// <summary>Marker entry (never sent): the item's look.</summary>
    private const string LookKey = "#look";

    internal static Look LookOf(IReadOnlyDictionary<string, string> item) => Enum.Parse<Look>(item[LookKey]);

    /// <summary><paramref name="on"/> in the original's style; null if the original is not a boolean.</summary>
    private static string? BoolLike(string original, bool on) => original.Trim().ToLowerInvariant() switch
    {
        "0" or "1" => on ? "1" : "0",
        "true" or "false" => on ? "true" : "false",
        _ => null,
    };
}

public static class ChaosEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new MysteryBuyEffect(),
        new SensRouletteEffect(),
        new MouseSwapEffect(),
        new ReverseControlsEffect(),
        new WeaponLockEffect("knife_only", "Knife Only", "Knife", "slot3", null),
        new WeaponLockEffect("pistol_only", "Pistol Only", "Pistol", "slot2", "no pistol"),
        new SpinCycleEffect(),
        new FloorGazerEffect(),
        new ShakyHandsEffect(),
        new HeldActionEffect("walk_only", "Walk Only", 12, "+sprint"), // in CS2 +sprint is walk
        new SpamEffect("crouch_spam", "Crouch Spam", "duck", 0.3, 0.5, 0.13, 0.16),
        new SpamEffect("reload_spam", "Reload Spam", "reload", 0.6, 1.0, 0.15, 0.15),
        new SpamEffect("inspect_spam", "Inspect Spam", "lookatweapon", 0.7, 1.0, 0.15, 0.15),
        new LeftHandedEffect(),
        new CvarEffect("no_crosshair", "No Crosshair", EffectCategory.Force, 15,
            _ => new Dictionary<string, string> { ["crosshair"] = "0" }),
        new CursedCrosshairEffect(), // id "huge_crosshair" kept so existing settings carry over
        new CvarEffect("no_hud", "No HUD", EffectCategory.Force, 15,
            _ => new Dictionary<string, string> { ["cl_draw_only_deathnotices"] = "1", ["crosshair"] = "0" }),
        new DropBombEffect(),
        new TeamChatEffect(),
        new RadioSpamEffect(),
    }.Concat(MoreEffects.All()).Concat(ScreenEffects.All()).Concat(MetaEffects.All()).Concat(QteEffects.All()).Concat(StreamEffects.All());
}
