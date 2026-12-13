using System.Collections.Concurrent;
using CS2Chaos.Binds;
using CS2Chaos.Gsi;

namespace CS2Chaos.Effects;

/// <summary>The effects added with the safeguard: input, game challenges, console looks and voting rules.</summary>
public static class StreamEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new InputLagEffect(),
        new BlockEffect("strafe_only", "Strafe Only", 15, "+forward", "+back"),
        new RecoilKickEffect(),
        new HotPotatoEffect(),
        new StickyKeyEffect(),
        new DontGetHitEffect(),
        new HeadshotsOnlyEffect(),
        new BountyEffect(),
        new PacifistEffect(),
        new RainbowCrosshairEffect(),
        new CvarEffect("giant_crosshair", "Giant Crosshair", EffectCategory.Force, 20, GiantCrosshair.Values, CursedCrosshairEffect.UnknownReason),
        new RainbowHudEffect(),
        new ComplimentEffect(),
        new VoteRuleEffect("double_down", "Double It and Give It to the Next Person", v => v.DoubleDown, v => v.SetDoubleDown()),
        new VoteRuleEffect("hydra", "Hydra", v => v.Hydra, v => v.SetHydra()),
        new ShieldEffect(),
        new ChatPicksGunEffect(),
        new InstantReplayEffect(),
    }.Concat(VoteModifiers.Guns.Select(g => (IEffect)new MysteryBuyEffect(g.Buy, g.Name)));
}

// ───────────────────────── input ─────────────────────────

/// <summary>
/// Input Lag: every key press and release reaches CS2 <see cref="LagSeconds"/> late. The keyboard hook swallows them
/// and the effect sends them again after the delay, in order. The mouse is not delayed (CS2 reads it through raw input).
/// Ending (or a pause) sends whatever is still waiting at once, so no key is left held.
/// </summary>
public sealed class InputLagEffect : InputEffectBase, IPerActivation
{
    public const double LagSeconds = 0.25;
    private readonly ConcurrentQueue<(InputKey Key, bool Down)> _incoming = new();
    private readonly List<(InputKey Key, bool Down, double At)> _waiting = new();
    private double _t;
    private bool _delaying;

    public InputLagEffect() : base("input_lag", "Input Lag", EffectCategory.Block, 15) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    public override string? WhyUnavailable(EffectContext ctx) =>
        ctx.Filter.DelayedByOther(this) ? "another effect is delaying keys" : null;

    public void ResetActivation() { _waiting.Clear(); while (_incoming.TryDequeue(out _)) { } _t = 0; }

    public override void Start(EffectContext ctx)
    {
        _delaying = ctx.Filter.BeginDelay(this, (k, down) => _incoming.Enqueue((k, down)));
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        while (_incoming.TryDequeue(out var e)) _waiting.Add((e.Key, e.Down, _t + LagSeconds));
        int sent = 0;
        foreach (var e in _waiting)
        {
            if (e.At > _t + 1e-9) break;
            Send(ctx, e.Key, e.Down);
            sent++;
        }
        _waiting.RemoveRange(0, sent);
    }

    public override void Stop(EffectContext ctx)
    {
        if (_delaying) ctx.Filter.EndDelay(this);
        _delaying = false;
        while (_incoming.TryDequeue(out var e)) _waiting.Add((e.Key, e.Down, _t));
        foreach (var e in _waiting) Send(ctx, e.Key, e.Down);
        _waiting.Clear();
    }

    private static void Send(EffectContext ctx, InputKey key, bool down)
    {
        if (down) ctx.Injector.Down(key); else ctx.Injector.Up(key);
    }
}

/// <summary>Recoil Kick: every shot kicks the view up hard: a big kick on the press, smaller ones while the trigger is held.</summary>
public sealed class RecoilKickEffect : InputEffectBase, IPerActivation
{
    public const double FirstKick = 7, HeldKick = 2.6, HeldEvery = 0.1, KickSeconds = 0.04;
    private readonly MouseGlide _glide = new();
    private bool _wasDown;
    private double _held;

    public RecoilKickEffect() : base("recoil_kick", "Recoil Kick", EffectCategory.Mouse, 15) { }

    protected override IReadOnlyList<string> RequiredActions => Array.Empty<string>();

    private static IReadOnlyList<InputKey> FireButtons(EffectContext ctx) =>
        BindKeys.MouseKeysFor(ctx.Console, new[] { "+attack" }).Select(MouseButtons.FromName).OfType<InputKey>().ToList();

    public override string? WhyUnavailable(EffectContext ctx) => FireButtons(ctx).Count == 0 ? "+attack is not on a mouse button" : null;

    public void ResetActivation() { _glide.Clear(); _wasDown = false; _held = 0; }

    public override void Stop(EffectContext ctx) { _glide.Clear(); _wasDown = false; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        bool down = FireButtons(ctx).Any(ctx.MouseDown);
        double kick = 0;
        if (down && !_wasDown) { kick = FirstKick; _held = 0; }
        else if (down)
        {
            _held += dt.TotalSeconds;
            if (_held >= HeldEvery) { kick = HeldKick; _held -= HeldEvery; }
        }
        _wasDown = down;
        if (kick > 0)
        {
            var side = RandomBetween(ctx, -0.35, 0.35) * kick; // a little sideways, like a real kick
            _glide.Add(ConsoleMath.CountsForDegrees(ctx.Console, side), -ConsoleMath.CountsForDegrees(ctx.Console, kick, pitch: true), KickSeconds);
        }
        _glide.Apply(ctx, dt);
    }
}

/// <summary>
/// Hot Potato: switch weapons every <see cref="Seconds"/> seconds or the one in your hand is dropped. A countdown sits
/// under the crosshair (over the game and on the overlay).
/// </summary>
public sealed class HotPotatoEffect : ConsoleEffectBase, IPerActivation, IEffectNote
{
    public const double Seconds = 3;
    private string? _holding;
    private double _left;
    private int _shown, _seed, _drops;

    public HotPotatoEffect() : base("hot_potato", "Hot Potato", EffectCategory.Force, 20) { }

    public string? Note => _drops == 0 ? null : _drops == 1 ? "1 dropped" : $"{_drops} dropped";

    public void ResetActivation() { _holding = null; _drops = 0; _seed = 0; }

    public override void Start(EffectContext ctx)
    {
        if (_seed == 0) _seed = ctx.Rng.Next(1, int.MaxValue);
        _holding = ctx.Game().ActiveWeapon?.Name;
        _left = Seconds;
        _shown = (int)Math.Ceiling(_left);
        ctx.Screen.Show(Id, ScreenKind.HotPotato, _seed, _shown);
    }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        var now = ctx.Game().ActiveWeapon?.Name;
        if (now is not null && now != _holding) { _holding = now; _left = Seconds; }
        _left -= dt.TotalSeconds;
        if (_left <= 0)
        {
            ctx.Console.Run("drop");
            _drops++;
            _left = Seconds;
            _holding = null; // whatever comes up next counts as the new one
        }
        var show = Math.Max(1, (int)Math.Ceiling(_left));
        if (show == _shown) return;
        _shown = show;
        ctx.Screen.SetStep(Id, show);
    }

    public override void Stop(EffectContext ctx)
    {
        ctx.Screen.Clear(Id);
        base.Stop(ctx);
    }
}

/// <summary>Sticky Key: one key (picked per activation from harmless binds) presses itself every 1.5-3 s.</summary>
public sealed class StickyKeyEffect : InputEffectBase, IPerActivation, IEffectNote
{
    /// <summary>Only actions that are safe to tap: never chat, console, buy, drop or disconnect.</summary>
    public static readonly (string Action, string Label)[] Actions =
    {
        ("+jump", "Jump"), ("+duck", "Crouch"), ("+reload", "Reload"), ("+lookatweapon", "Inspect"), ("+use", "Use"),
        ("slot1", "Primary"), ("slot2", "Pistol"), ("slot3", "Knife"), ("lastinv", "Last weapon"),
    };
    private readonly RandomInterval _interval = new(1.5, 3);
    private (string Action, string Label)? _picked;

    public StickyKeyEffect() : base("sticky_key", "Sticky Key", EffectCategory.Force, 15) { }

    protected override IReadOnlyList<string> RequiredActions => Actions.Select(a => a.Action).ToList();

    public string? Note => _picked is { } p ? $"Stuck: {p.Label}" : null;

    public void ResetActivation() { _interval.Reset(); _picked = null; }

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        var binds = ctx.Binds();
        if (_picked is null)
        {
            var bound = Actions.Where(a => BindKeys.KeyboardKeysFor(binds, a.Action).Count > 0).ToList();
            if (bound.Count == 0) return;
            _picked = bound[ctx.Rng.Next(bound.Count)];
        }
        if (!_interval.Advance(ctx.Rng, dt)) return;
        if (BindKeys.KeyboardKeysFor(binds, _picked.Value.Action) is [var key, ..]) HumanTap(ctx, key);
    }
}

// ───────────────────────── game challenges (read from GSI) ─────────────────────────

/// <summary>Base for challenges that watch the game: Meta (not gated), they only look while the streamer is playing.</summary>
public abstract class GameChallengeEffect : IEffect, IPerActivation, IDecidedEffect, IEffectNote
{
    protected GameChallengeEffect(string id, string name, double seconds)
    {
        Id = id;
        Name = name;
        DefaultDuration = TimeSpan.FromSeconds(seconds);
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration { get; }
    public string? Note { get; protected set; }
    protected bool Done;

    public virtual string? WhyUnavailable(EffectContext ctx) => null;
    public virtual void ResetActivation() { Done = false; Note = null; }
    public void Start(EffectContext ctx) { }
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) => Done = true;
    public void Decided(EffectContext ctx) { }
    public bool Finished(EffectContext ctx) => Done;

    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (Done) return;
        var g = ctx.Game();
        if (g.Activity is not null && g.Activity != "playing") return;
        Watch(ctx, g, dt);
    }

    protected abstract void Watch(EffectContext ctx, GameState g, TimeSpan dt);

    /// <summary>A random effect as a punishment or a gift; its name, or null if nothing can run.</summary>
    protected static string? RunRandom(EffectContext ctx)
    {
        var pick = ctx.Director.Pick(1, fx => fx.Category is not (EffectCategory.Challenge or EffectCategory.Meta));
        if (pick.Count == 0) return null;
        ctx.Director.Run(pick[0].Id);
        return pick[0].Name;
    }
}

/// <summary>Don't Get Hit: losing any health in the next 20 s sets off a random effect.</summary>
public sealed class DontGetHitEffect : GameChallengeEffect
{
    private int? _health;

    public DontGetHitEffect() : base("dont_get_hit", "Don't Get Hit", 20) { }

    public override void ResetActivation() { base.ResetActivation(); _health = null; }

    protected override void Watch(EffectContext ctx, GameState g, TimeSpan dt)
    {
        if (g.Health is not { } hp) return;
        if (g.RoundPhase is "freezetime" or "over" || (_health is null && hp == 0)) { _health = hp > 0 ? hp : null; return; }
        if (_health is { } before && hp < before)
        {
            Done = true;
            Note = RunRandom(ctx) is { } name ? $"Hit! Punishment: {name}" : "Hit!";
            return;
        }
        if (hp > 0) _health = hp; // healing or a new round raises the bar
    }
}

/// <summary>Headshots Only: for 60 s, every kill that isn't a headshot gives chat a free random effect.</summary>
public sealed class HeadshotsOnlyEffect : GameChallengeEffect
{
    private int? _kills, _hs;
    private int _gifts;

    public HeadshotsOnlyEffect() : base("headshots_only", "Headshots Only", 60) { }

    public override void ResetActivation() { base.ResetActivation(); _kills = _hs = null; _gifts = 0; }

    protected override void Watch(EffectContext ctx, GameState g, TimeSpan dt)
    {
        if (g.RoundKills is not { } kills || g.RoundHeadshots is not { } hs) return;
        if (_kills is null || kills < _kills) { _kills = kills; _hs = hs; return; } // first look, or a new round
        int newKills = kills - _kills.Value, newHs = hs - _hs!.Value;
        _kills = kills;
        _hs = hs;
        for (int i = newHs; i < newKills; i++)
        {
            if (RunRandom(ctx) is null) break;
            _gifts++;
        }
        if (_gifts > 0) Note = _gifts == 1 ? "1 body shot: chat got an effect" : $"{_gifts} body shots: chat got {_gifts} effects";
    }
}

/// <summary>Bounty: the streamer's next kill (within 2 minutes) ends every running effect.</summary>
public sealed class BountyEffect : GameChallengeEffect
{
    private int? _kills;

    public BountyEffect() : base("bounty", "Bounty", 120) { }

    public override void ResetActivation() { base.ResetActivation(); _kills = null; Note = "Next kill clears everything"; }

    protected override void Watch(EffectContext ctx, GameState g, TimeSpan dt)
    {
        if (g.RoundKills is not { } kills) return;
        if (_kills is null || kills < _kills) { _kills = kills; return; }
        if (kills <= _kills) return;
        Done = true;
        foreach (var id in ctx.Director.ActiveIds().Where(i => i != Id)) ctx.Director.End(id);
        Note = "Bounty claimed";
    }
}

/// <summary>Pacifist: don't fire for 30 s (while alive). Shooting means Knife Only.</summary>
public sealed class PacifistEffect : GameChallengeEffect
{
    public const double PunishSeconds = 20;
    private bool _armed;

    public PacifistEffect() : base("pacifist", "Pacifist", 30) { }

    public override void ResetActivation() { base.ResetActivation(); _armed = false; Note = "Don't shoot"; }

    private static IReadOnlyList<InputKey> FireButtons(EffectContext ctx) =>
        BindKeys.MouseKeysFor(ctx.Console, new[] { "+attack" }).Select(MouseButtons.FromName).OfType<InputKey>().ToList();

    public override string? WhyUnavailable(EffectContext ctx) => FireButtons(ctx).Count == 0 ? "+attack is not on a mouse button" : null;

    protected override void Watch(EffectContext ctx, GameState g, TimeSpan dt)
    {
        if (!g.IsSelfAlive || g.RoundPhase != "live" || !ctx.InputTargetFocused()) { _armed = false; return; }
        bool down = FireButtons(ctx).Any(ctx.MouseDown);
        if (!_armed) { _armed = !down; return; } // a trigger already held when it started doesn't count
        if (!down) return;
        Done = true;
        Note = "Fired! Knife only";
        ctx.Director.Run("knife_only", TimeSpan.FromSeconds(PunishSeconds));
    }
}

// ───────────────────────── console looks ─────────────────────────

/// <summary>Rainbow Crosshair: the crosshair colour runs through the rainbow.</summary>
public sealed class RainbowCrosshairEffect : ConsoleEffectBase, IPerActivation
{
    public const double Every = 0.3;
    private static readonly string[] Needed = { "cl_crosshaircolor", "cl_crosshaircolor_r", "cl_crosshaircolor_g", "cl_crosshaircolor_b" };
    private double _t, _since;

    public RainbowCrosshairEffect() : base("rainbow_crosshair", "Rainbow Crosshair", EffectCategory.Force, 20) { }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        Needed.All(n => ctx.Console.OriginalCvar(n) is not null) ? null : CursedCrosshairEffect.UnknownReason;

    public void ResetActivation() { _t = 0; _since = Every; }

    public override void Start(EffectContext ctx) => Show(ctx);

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _t += dt.TotalSeconds;
        _since += dt.TotalSeconds;
        if (_since >= Every) Show(ctx);
    }

    private void Show(EffectContext ctx)
    {
        _since = 0;
        var (r, g, b) = Hue(_t * 0.5 % 1);
        static string I(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);
        ctx.Console.SetCvars(Id, new Dictionary<string, string>
        {
            ["cl_crosshaircolor"] = "5", ["cl_crosshaircolor_r"] = I(r), ["cl_crosshaircolor_g"] = I(g), ["cl_crosshaircolor_b"] = I(b),
        });
    }

    /// <summary>A fully saturated colour for hue 0..1.</summary>
    public static (int R, int G, int B) Hue(double h)
    {
        double x = h * 6;
        int i = (int)x % 6;
        double f = x - Math.Floor(x);
        int up = (int)Math.Round(255 * f), down = 255 - up;
        return i switch
        {
            0 => (255, up, 0),
            1 => (down, 255, 0),
            2 => (0, 255, up),
            3 => (0, down, 255),
            4 => (up, 0, 255),
            _ => (255, 0, down),
        };
    }
}

/// <summary>Giant Crosshair: a huge static cross. Only cvars whose original is known are set.</summary>
public static class GiantCrosshair
{
    public static IReadOnlyDictionary<string, string>? Values(EffectContext ctx)
    {
        var want = new Dictionary<string, string>
        {
            ["cl_crosshairstyle"] = "4", ["cl_crosshair_length"] = "140", ["cl_crosshair_thickness"] = "14", ["cl_crosshair_gap"] = "-4",
            ["cl_crosshair_drawoutline"] = "1", ["cl_crosshairdot"] = "0",
        };
        var known = want.Where(p => ctx.Console.OriginalCvar(p.Key) is not null).ToDictionary(p => p.Key, p => p.Value);
        return known.ContainsKey("cl_crosshair_length") || known.ContainsKey("cl_crosshair_thickness") ? known : null;
    }
}

/// <summary>Rainbow HUD: the HUD colour cycles through CS2's colours.</summary>
public sealed class RainbowHudEffect : ConsoleEffectBase, IPerActivation
{
    public const double Every = 0.6;
    private double _since;
    private int _color;

    public RainbowHudEffect() : base("rainbow_hud", "Rainbow HUD", EffectCategory.Force, 20) { }

    protected override string? WhyElseUnavailable(EffectContext ctx) =>
        ctx.Console.OriginalCvar("cl_hud_color") is null ? "HUD colour setting unknown" : null;

    public void ResetActivation() { _since = Every; _color = 0; }

    public override void Start(EffectContext ctx) => Next(ctx);

    public override void Tick(EffectContext ctx, TimeSpan dt)
    {
        _since += dt.TotalSeconds;
        if (_since >= Every) Next(ctx);
    }

    private void Next(EffectContext ctx)
    {
        _since = 0;
        _color = _color % 10 + 1; // CS2's HUD colours are 1-10
        ctx.Console.SetCvars(Id, new Dictionary<string, string> { ["cl_hud_color"] = _color.ToString(System.Globalization.CultureInfo.InvariantCulture) });
    }
}

/// <summary>Compliment the Enemy: says one nice, constant line in all chat. One-shot, off by default.</summary>
public sealed class ComplimentEffect : ConsoleEffectBase, IPerActivation, IEffect
{
    // Constant text only (no quotes, no semicolons): chat/user input never reaches the console.
    public static readonly string[] Lines =
    {
        "honestly you are all really good at this game",
        "that last round was clean, respect",
        "your crosshair placement is inspiring",
        "i hope you all have a lovely day",
        "whoever is playing awp on your team, teach me",
    };
    private bool _done;

    public ComplimentEffect() : base("compliment", "Compliment the Enemy", EffectCategory.Force, 0) { }

    public bool EnabledByDefault => false;

    public void ResetActivation() => _done = false;

    public override void Start(EffectContext ctx)
    {
        if (_done) return;
        _done = true;
        ctx.Console.Run("say " + Lines[ctx.Rng.Next(Lines.Length)]);
    }
}

// ───────────────────────── chat and voting ─────────────────────────

/// <summary>One-shot: changes the next vote (Double Down, Hydra). Unavailable while the change is already waiting.</summary>
public sealed class VoteRuleEffect : IEffect
{
    private readonly Func<VoteModifiers, bool> _pending;
    private readonly Action<VoteModifiers> _set;

    public VoteRuleEffect(string id, string name, Func<VoteModifiers, bool> pending, Action<VoteModifiers> set)
    {
        Id = id;
        Name = name;
        _pending = pending;
        _set = set;
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;
    public string? WhyUnavailable(EffectContext ctx) => _pending(ctx.Votes) ? "already waiting for the next vote" : null;
    public void Start(EffectContext ctx) => _set(ctx.Votes);
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>Streamer's Shield: the streamer gets a shield; the shield key ends the newest running effect.</summary>
public sealed class ShieldEffect : IEffect
{
    public const int MaxShields = 2;
    public string Id => "shield";
    public string Name => "Streamer's Shield";
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;
    public string? WhyUnavailable(EffectContext ctx) => ctx.Votes.Shields >= MaxShields ? "the streamer already has shields" : null;
    public void Start(EffectContext ctx) => ctx.Votes.AddShield();
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>Chat Picks the Gun: the next vote is AK-47, AWP or Negev, and the winner is bought at the next freezetime.</summary>
public sealed class ChatPicksGunEffect : IEffect
{
    public string Id => "chat_gun";
    public string Name => "Chat Picks the Gun";
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;
    public string? WhyUnavailable(EffectContext ctx) =>
        !ctx.Console.Ready ? ctx.Console.UnavailableReason ?? ConsoleEffectBase.NotReadyReason
        : ctx.Votes.GunVote ? "already waiting for the next vote" : null;
    public void Start(EffectContext ctx) => ctx.Votes.SetGunVote();
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>Instant Replay: runs the last effect again (the last one that wasn't a rule about other effects).</summary>
public sealed class InstantReplayEffect : IEffect
{
    public string Id => "instant_replay";
    public string Name => "Instant Replay";
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;

    public string? WhyUnavailable(EffectContext ctx) => ctx.Director.LastRun switch
    {
        null => "nothing to replay yet",
        { } id when ctx.Director.IsActive(id) => "the last effect is still running",
        _ => null,
    };

    public void Start(EffectContext ctx)
    {
        if (ctx.Director.LastRun is { } id && !ctx.Director.IsActive(id)) ctx.Director.Run(id);
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}
