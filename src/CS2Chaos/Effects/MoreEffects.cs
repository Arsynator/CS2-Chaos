using CS2Chaos.Binds;

namespace CS2Chaos.Effects;

public static class MoreEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new MouseDriftEffect(),
        new WhosBehindMeEffect(),
        new SneezeEffect(),
        new PogoEffect(),
        new ReverseControlsEffect("moonwalk", "Moonwalk", 12, ReverseControlsEffect.ForwardBack),
        new SprayOnlyEffect(),
        new GrenadePartyEffect(),
        new ViewmodelDanceEffect(),
        new EcoRoundEffect(),
        new FullUtilityEffect(),
    };
}

/// <summary>
/// Injected mouse moves spread over time: each <see cref="Add"/> is a move of (x, y) counts over a number of seconds,
/// moves overlap, and <see cref="Step"/> returns the whole counts due in a tick (the rounding remainder carries over).
/// </summary>
public sealed class MouseGlide
{
    private sealed class Move { public double X, Y, Seconds, Done; }
    private readonly List<Move> _moves = new();
    private double _remX, _remY;

    public bool Moving => _moves.Count > 0;

    public void Clear() { _moves.Clear(); _remX = _remY = 0; }

    public void Add(double x, double y, double seconds) =>
        _moves.Add(new Move { X = x, Y = y, Seconds = Math.Max(1e-3, seconds) });

    public (int X, int Y) Step(TimeSpan dt)
    {
        double x = _remX, y = _remY;
        foreach (var m in _moves)
        {
            var part = Math.Min(m.Seconds - m.Done, dt.TotalSeconds);
            m.Done += part;
            x += m.X * part / m.Seconds;
            y += m.Y * part / m.Seconds;
        }
        _moves.RemoveAll(m => m.Done >= m.Seconds - 1e-9);
        int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
        _remX = x - ix;
        _remY = y - iy;
        return (ix, iy);
    }

    /// <summary>Steps and sends the move, if any.</summary>
    public void Apply(EffectContext ctx, TimeSpan dt)
    {
        var (x, y) = Step(dt);
        if (x != 0 || y != 0) ctx.Injector.MoveMouse(x, y);
    }
}

/// <summary>The view creeps sideways at 9 degrees per second (side picked per activation) and a little up or down.</summary>
public sealed class MouseDriftEffect : InputEffectBase, IPerActivation
{
    public const double YawPerSecond = 9, PitchPerSecond = 1.5;
    private double _dirX, _dirY, _remX, _remY;

    public MouseDriftEffect() : base("mouse_drift", "Mouse Drift", EffectCategory.Mouse, 15) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _dirX = 0; _remX = _remY = 0; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_dirX == 0)
        {
            _dirX = ctx.Rng.Next(2) == 0 ? -1 : 1;
            _dirY = ctx.Rng.Next(2) == 0 ? -1 : 1;
        }
        var x = _dirX * ConsoleMath.CountsForDegrees(ctx.Console, YawPerSecond) * dt.TotalSeconds + _remX;
        var y = _dirY * ConsoleMath.CountsForDegrees(ctx.Console, PitchPerSecond, pitch: true) * dt.TotalSeconds + _remY;
        int ix = (int)Math.Round(x), iy = (int)Math.Round(y);
        _remX = x - ix;
        _remY = y - iy;
        if (ix != 0 || iy != 0) ctx.Injector.MoveMouse(ix, iy);
    }
}

/// <summary>Every 3-5 s the view snaps round 180 degrees (over 0.15 s), alternating left and right turns.</summary>
public sealed class WhosBehindMeEffect : InputEffectBase, IPerActivation
{
    public const double TurnSeconds = 0.15;
    private readonly RandomInterval _interval = new(3, 5);
    private readonly MouseGlide _glide = new();
    private int _side = 1;

    public WhosBehindMeEffect() : base("whos_behind_me", "Who's Behind Me", EffectCategory.Mouse, 12) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _interval.Reset(); _glide.Clear(); _side = 1; }

    public override void Stop(EffectContext ctx) => _glide.Clear(); // a half turn is not finished after a pause

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_interval.Advance(ctx.Rng, dt))
        {
            _glide.Add(_side * ConsoleMath.CountsForDegrees(ctx.Console, 180), 0, TurnSeconds);
            _side = -_side;
        }
        _glide.Apply(ctx, dt);
    }
}

/// <summary>Every 2-4.5 s a sudden flick of 15-35 degrees, mostly upwards, over 0.07 s (no return).</summary>
public sealed class SneezeEffect : InputEffectBase, IPerActivation
{
    public const double FlickSeconds = 0.07;
    private readonly RandomInterval _interval = new(2, 4.5);
    private readonly MouseGlide _glide = new();

    public SneezeEffect() : base("sneeze", "Sneeze", EffectCategory.Mouse, 12) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public void ResetActivation() { _interval.Reset(); _glide.Clear(); }

    public override void Stop(EffectContext ctx) => _glide.Clear();

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_interval.Advance(ctx.Rng, dt))
        {
            var deg = RandomBetween(ctx, 15, 35);
            // Up is negative y. Between 30 degrees left of straight up and 30 right of it.
            var angle = -Math.PI / 2 + RandomBetween(ctx, -Math.PI / 6, Math.PI / 6);
            _glide.Add(Math.Cos(angle) * ConsoleMath.CountsForDegrees(ctx.Console, deg),
                Math.Sin(angle) * ConsoleMath.CountsForDegrees(ctx.Console, deg, pitch: true), FlickSeconds);
        }
        _glide.Apply(ctx, dt);
    }
}

/// <summary>Physical mouse buttons by their CS2 key names (wheels have no held state).</summary>
public static class MouseButtons
{
    public static InputKey? FromName(string name) => name.ToUpperInvariant() switch
    {
        "MOUSE1" => InputKey.Mouse(1),
        "MOUSE2" => InputKey.Mouse(2),
        "MOUSE3" => InputKey.Mouse(3),
        "MOUSE4" => InputKey.Mouse(4),
        "MOUSE5" => InputKey.Mouse(5),
        _ => null,
    };
}

/// <summary>
/// You jump every time you shoot: a jump tap on each press of a mouse button bound to +attack, and again every
/// 0.7 s while it is held. Needs +jump bound to a key.
/// </summary>
public sealed class PogoEffect : InputEffectBase, IPerActivation
{
    public const double RepeatSeconds = 0.7;
    private bool _wasDown;
    private double _held;

    public PogoEffect() : base("pogo", "Pogo", EffectCategory.Force, 15) { }

    protected override IReadOnlyList<string> RequiredActions { get; } = new[] { "+jump" };

    public void ResetActivation() { _wasDown = false; _held = 0; }

    private static IReadOnlyList<InputKey> FireButtons(EffectContext ctx) =>
        BindKeys.MouseKeysFor(ctx.Console, new[] { "+attack" }).Select(MouseButtons.FromName).OfType<InputKey>().ToList();

    public override string? WhyUnavailable(EffectContext ctx) =>
        base.WhyUnavailable(ctx) ?? (FireButtons(ctx).Count == 0 ? "+attack is not on a mouse button" : null);

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        bool down = FireButtons(ctx).Any(ctx.MouseDown);
        bool jump = false;
        if (down && !_wasDown) { jump = true; _held = 0; }
        else if (down)
        {
            _held += dt.TotalSeconds;
            if (_held >= RepeatSeconds) { jump = true; _held -= RepeatSeconds; }
        }
        _wasDown = down;
        if (jump && ctx.Binds().FirstKeyFor("+jump") is { } key) HumanTap(ctx, key);
    }
}

/// <summary>
/// No tapping: the mouse buttons bound to +attack are unbound through the console, and the app fires instead. Each
/// press holds +attack for at least <see cref="HoldSeconds"/>, longer while the button stays down.
/// </summary>
public sealed class SprayOnlyEffect : ConsoleEffectBase, IPerActivation
{
    public const double HoldSeconds = 1.0;
    private bool _wasDown, _firing;
    private double _t, _releaseAt;

    public SprayOnlyEffect() : base("spray_only", "Spray Only", EffectCategory.Force, 12) { }

    public void ResetActivation() { _wasDown = _firing = false; _t = _releaseAt = 0; }

    private static IReadOnlyList<string> FireKeys(EffectContext ctx) =>
        BindKeys.MouseKeysFor(ctx.Console, new[] { "+attack" }).Where(k => MouseButtons.FromName(k) is not null).ToList();

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        FireKeys(ctx).Count == 0 ? "+attack is not on a mouse button" : null;

    public override void Start(EffectContext ctx)
    {
        var keys = FireKeys(ctx);
        if (keys.Count == 0) return;
        var held = HoldActionsOf(ctx, keys);
        ctx.Console.SetBinds(Id, keys.ToDictionary(k => k, _ => (string?)null, StringComparer.OrdinalIgnoreCase));
        ReleaseHoldActions(ctx, held); // journals "-attack" as the restore: whatever happens, the trigger is let go
        _wasDown = _firing = false;
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        bool down = FireKeys(ctx).Select(MouseButtons.FromName).OfType<InputKey>().Any(ctx.MouseDown);
        if (down && !_wasDown)
        {
            _releaseAt = _t + HoldSeconds;
            if (!_firing) { ctx.Console.Run("+attack"); _firing = true; }
        }
        if (down) _releaseAt = Math.Max(_releaseAt, _t);
        _wasDown = down;
        if (_firing && !down && _t >= _releaseAt)
        {
            ctx.Console.Run("-attack");
            _firing = false;
        }
    }

    public override void Stop(EffectContext ctx)
    {
        _firing = false;
        base.Stop(ctx); // the restore sends "-attack" and gives the buttons back
    }
}

/// <summary>
/// Throws every grenade you carry, one after the other (up to five): draw it with its slot command, +attack after
/// 0.9 s, release 0.25 s later, the next one 0.75 s after that. Only throws with a grenade in hand (GSI).
/// </summary>
public sealed class GrenadePartyEffect : ConsoleEffectBase, IPerActivation, IEffectNote
{
    private enum Stage { Draw, InHand, Attack, Release, Done }
    public const int MaxThrows = 5;
    /// <summary>Longest wait for GSI to show the grenade in hand after its slot command.</summary>
    public const double DrawSeconds = 1.5;
    /// <summary>From the grenade showing in hand to the throw: its deploy animation.</summary>
    public const double DeploySeconds = 0.5;
    public const double HoldSeconds = 0.25, GapSeconds = 0.75;
    public const string NoGrenadeNote = "Couldn't pull out a grenade";
    private Stage _stage;
    private double _wait;
    private int _throws, _misses;

    public GrenadePartyEffect() : base("grenade_party", "Grenade Party", EffectCategory.Force, 10) { }

    protected override string? WhyElseUnavailable(EffectContext ctx) => YeetEffect.Grenade(ctx.Game()) is null ? "no grenade" : null;

    public void ResetActivation() { _stage = Stage.Draw; _wait = 0; _throws = _misses = 0; Note = null; }

    public string? Note { get; private set; }

    public override void Start(EffectContext ctx)
    {
        if (_stage == Stage.Done) return;
        _stage = Stage.Draw; // first start, or a resume: (re)draw before throwing
        _wait = 0;
        Step(ctx);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        if (_stage == Stage.Done) return;
        _wait -= dt.TotalSeconds;
        Step(ctx);
    }

    private void Step(EffectContext ctx)
    {
        var g = ctx.Game();
        if (_stage == Stage.InHand)
        {
            // Polled every tick: throw as soon as GSI shows the grenade out (plus its deploy), not after a fixed guess.
            if (g.ActiveWeapon?.Type == "Grenade") { _stage = Stage.Attack; _wait = DeploySeconds; return; }
            if (_wait > 1e-9) return;
            // The switch didn't happen: try again, but never fire a gun.
            if (++_misses >= 2) { Finish(NoGrenadeNote); return; }
            _stage = Stage.Draw;
        }
        if (_wait > 1e-9) return;
        switch (_stage)
        {
            case Stage.Draw:
                if (_throws >= MaxThrows || YeetEffect.Grenade(g) is not { } nade)
                {
                    Finish(_throws == 0 ? NoGrenadeNote : "Out of grenades");
                    return;
                }
                ctx.Console.Run(WeaponSlots.ForGrenade(nade)!);
                _stage = Stage.InHand;
                _wait = DrawSeconds;
                break;
            case Stage.Attack:
                if (g.ActiveWeapon?.Type != "Grenade") { _stage = Stage.Draw; return; } // swapped away meanwhile
                ctx.Console.Apply(Id, "+attack", "-attack");
                _stage = Stage.Release;
                _wait = HoldSeconds;
                break;
            case Stage.Release:
                ctx.Console.Restore(Id);
                _throws++;
                _misses = 0;
                Note = _throws == 1 ? "1 thrown" : _throws + " thrown";
                _stage = Stage.Draw;
                _wait = GapSeconds;
                break;
        }
    }

    private void Finish(string note)
    {
        _stage = Stage.Done;
        Note = note;
    }
}

/// <summary>
/// The gun floats around the screen: viewmodel_offset_x/y/z and viewmodel_fov follow slow waves inside CS2's allowed
/// ranges, set every 0.3 s. Needs the originals (restored at the end).
/// </summary>
public sealed class ViewmodelDanceEffect : ConsoleEffectBase, IPerActivation
{
    public const double UpdateSeconds = 0.3;
    private static readonly string[] Cvars = { "viewmodel_offset_x", "viewmodel_offset_y", "viewmodel_offset_z", "viewmodel_fov" };
    private double _t, _sinceUpdate;

    public ViewmodelDanceEffect() : base("viewmodel_dance", "Viewmodel Dance", EffectCategory.Force, 15) { }

    public void ResetActivation() { _t = 0; _sinceUpdate = 0; }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        Cvars.All(c => ConsoleMath.Original(ctx.Console, c) is not null) ? null : "viewmodel settings unknown";

    /// <summary>The pose at <paramref name="t"/> seconds: x in [-2, 2.5], y and z in [-2, 2], fov in [54, 68].</summary>
    public static IReadOnlyDictionary<string, string> Pose(double t) => new Dictionary<string, string>
    {
        ["viewmodel_offset_x"] = ConsoleMath.Format(0.25 + 2.25 * Math.Sin(1.9 * t), 2),
        ["viewmodel_offset_y"] = ConsoleMath.Format(2 * Math.Sin(1.3 * t + 1), 2),
        ["viewmodel_offset_z"] = ConsoleMath.Format(2 * Math.Sin(2.3 * t + 2), 2),
        ["viewmodel_fov"] = ConsoleMath.Format(61 + 7 * Math.Sin(0.9 * t), 1),
    };

    public override void Start(EffectContext ctx)
    {
        ctx.Console.SetCvars(Id, Pose(_t));
        _sinceUpdate = 0;
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        _sinceUpdate += dt.TotalSeconds;
        if (_sinceUpdate < UpdateSeconds) return;
        _sinceUpdate = 0;
        ctx.Console.SetCvars(Id, Pose(_t));
    }
}

/// <summary>
/// Base for the round-start buy effects: they run in freezetime (BuyTime) and end once the freezetime they ran in is
/// over, instead of waiting for the next one.
/// </summary>
public abstract class FreezetimeEffect : ConsoleEffectBase, IPerActivation, IDecidedEffect, IEffect // IEffect again: Phase must override the interface default
{
    private bool _started, _running, _sawFreezetime;

    protected FreezetimeEffect(string id, string name, double seconds) : base(id, name, EffectCategory.Force, seconds) { }

    public EffectPhase Phase => EffectPhase.BuyTime;

    public virtual void ResetActivation() => _started = _running = _sawFreezetime = false;

    public void Decided(EffectContext ctx) { }
    public void TickDecided(EffectContext ctx, TimeSpan dt) { }

    public bool Finished(EffectContext ctx)
    {
        if (!_started) return false;
        if (ctx.Game().RoundPhase == "freezetime") { _sawFreezetime = true; return false; }
        return _sawFreezetime || !_running;
    }

    public override void Start(EffectContext ctx)
    {
        _started = _running = true;
        if (ctx.Game().RoundPhase == "freezetime") _sawFreezetime = true;
        OnStart(ctx);
    }

    protected abstract void OnStart(EffectContext ctx);

    public override void Stop(EffectContext ctx)
    {
        _running = false;
        base.Stop(ctx);
    }
}

/// <summary>Eco round: every key that opens the buy menu or buys is unbound for the round start.</summary>
public sealed class EcoRoundEffect : FreezetimeEffect
{
    public EcoRoundEffect() : base("eco_round", "Eco Round", 30) { }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        MysteryBuyEffect.BuyKeys(ctx).Count == 0 ? "no buy keys bound" : null;

    protected override void OnStart(EffectContext ctx)
    {
        var block = MysteryBuyEffect.BuyKeys(ctx).ToDictionary(k => k, _ => (string?)null, StringComparer.OrdinalIgnoreCase);
        if (block.Count > 0) ctx.Console.SetBinds(Id, block);
    }
}

/// <summary>
/// Buys armor, a kit and a full set of grenades at round start, in this order: whatever the money doesn't cover is
/// simply not bought by the game.
/// </summary>
public sealed class FullUtilityEffect : FreezetimeEffect
{
    private bool _bought;

    public FullUtilityEffect() : base("full_utility", "Full Utility", 30) { }

    public override void ResetActivation() { base.ResetActivation(); _bought = false; }

    /// <summary>The buy commands for a team (null = unknown: both fire grenades are tried).</summary>
    public static IReadOnlyList<string> Buys(string? team)
    {
        var list = new List<string> { "buy vesthelm", "buy vest" };
        if (team != "T") list.Add("buy defuser");
        list.AddRange(new[] { "buy smokegrenade", "buy flashbang", "buy hegrenade" });
        if (team != "CT") list.Add("buy molotov");
        if (team != "T") list.Add("buy incgrenade");
        list.Add("buy flashbang");
        return list;
    }

    protected override void OnStart(EffectContext ctx)
    {
        if (_bought) return;
        _bought = true;
        foreach (var b in Buys(ctx.Game().Team)) ctx.Console.Run(b);
    }
}
