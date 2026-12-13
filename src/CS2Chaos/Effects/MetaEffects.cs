using CS2Chaos.Core;

namespace CS2Chaos.Effects;

/// <summary>Effects the streamer has switched on that could run right now: what a vote may offer.</summary>
public static class EffectPool
{
    /// <param name="include">Checked before availability, so a meta effect asking for the pool never asks itself.</param>
    public static List<IEffect> Eligible(EffectCatalog catalog, AppSettings settings, bool gatedOk, EffectContext ctx,
        Func<IEffect, bool>? include = null)
    {
        var pool = new List<IEffect>();
        foreach (var fx in catalog.All)
        {
            if (fx.Hidden) continue;
            if (include is not null && !include(fx)) continue;
            if (!(settings.Effects.TryGetValue(fx.Id, out var s) ? s.Enabled : fx.EnabledByDefault)) continue;
            if (fx.Category.IsGated() && !gatedOk) continue;
            string? why;
            try { why = fx.WhyUnavailable(ctx); }
            catch { continue; }
            if (why is not null) continue;
            pool.Add(fx);
        }
        return pool;
    }
}

/// <summary>What the meta effects may do with other effects.</summary>
public interface IChaosDirector
{
    /// <summary>
    /// Up to <paramref name="count"/> distinct random effects that are switched on, can run now, are not meta effects and
    /// are not already active, minus those <paramref name="filter"/> rejects. Fewer (or none) when not enough qualify.
    /// </summary>
    IReadOnlyList<IEffect> Pick(int count, Func<IEffect, bool>? filter = null);

    /// <summary>Starts an effect as if chat had voted for it (the vote waits for it). Null duration = its configured one.</summary>
    ActivationResult Run(string id, TimeSpan? duration = null);

    bool IsActive(string id);

    /// <summary>Ends an effect now; nothing happens if it is not active.</summary>
    void End(string id);

    /// <summary>The next voted effect that has a duration runs <paramref name="factor"/> times as long.</summary>
    void StretchNextVoted(double factor);

    /// <summary>Ids of every active effect, oldest first.</summary>
    IReadOnlyList<string> ActiveIds() => Array.Empty<string>();

    /// <summary>The last effect started that isn't a rule about other effects (Instant Replay), or null.</summary>
    string? LastRun => null;
}

public sealed class NoDirector : IChaosDirector
{
    public static readonly NoDirector Instance = new();
    public IReadOnlyList<IEffect> Pick(int count, Func<IEffect, bool>? filter = null) => Array.Empty<IEffect>();
    public ActivationResult Run(string id, TimeSpan? duration = null) => ActivationResult.Unavailable;
    public bool IsActive(string id) => false;
    public void End(string id) { }
    public void StretchNextVoted(double factor) { }
}

/// <summary>
/// The app's director: picks from the same pool a vote draws from and starts effects through the engine. Effects call
/// it from inside the engine (its lock is re-entrant), so <see cref="Attach"/> the engine once it exists.
/// </summary>
public sealed class ChaosDirector : IChaosDirector
{
    private readonly EffectCatalog _catalog;
    private readonly Func<AppSettings> _settings;
    private readonly Func<bool> _gatedOk;
    private readonly Func<IEffect, AppSettings, TimeSpan> _duration;
    private readonly Random _rng;
    private EffectEngine? _engine;
    private EffectContext? _ctx;

    public ChaosDirector(EffectCatalog catalog, Func<AppSettings> settings, Func<bool> gatedOk,
        Func<IEffect, AppSettings, TimeSpan> duration, Random rng)
    {
        _catalog = catalog;
        _settings = settings;
        _gatedOk = gatedOk;
        _duration = duration;
        _rng = rng;
    }

    public void Attach(EffectEngine engine, EffectContext ctx)
    {
        _engine = engine;
        _ctx = ctx;
    }

    public IReadOnlyList<IEffect> Pick(int count, Func<IEffect, bool>? filter = null)
    {
        if (_engine is null || _ctx is null || count <= 0) return Array.Empty<IEffect>();
        var active = _engine.ActiveIds().ToHashSet(StringComparer.Ordinal);
        var pool = EffectPool.Eligible(_catalog, _settings(), _gatedOk(), _ctx,
            fx => fx.Category != EffectCategory.Meta && !fx.Hidden && !active.Contains(fx.Id) && (filter is null || filter(fx)));
        var take = Math.Min(count, pool.Count);
        for (var i = 0; i < take; i++)
        {
            var j = i + _rng.Next(pool.Count - i);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        return pool.GetRange(0, take);
    }

    public ActivationResult Run(string id, TimeSpan? duration = null)
    {
        if (_engine is null || _catalog.Get(id) is not { } fx) return ActivationResult.UnknownId;
        return _engine.Activate(id, duration ?? _duration(fx, _settings()), fromVote: true);
    }

    public bool IsActive(string id) => _engine?.IsActive(id) ?? false;
    public void End(string id) => _engine?.End(id);
    public void StretchNextVoted(double factor) => _engine?.StretchNextVoted(factor);
    public IReadOnlyList<string> ActiveIds() => _engine?.ActiveIds() ?? Array.Empty<string>();
    public string? LastRun => _engine?.LastRunId;
}

public static class MetaEffects
{
    public static IEnumerable<IEffect> All() => new IEffect[]
    {
        new PickAndRunEffect("double_trouble", "Double Trouble", 2),
        new MysteryEffect(),
        new OvertimeEffect(),
        new KillToCleanseEffect(),
        new ChallengeEffect("silent_round", "Silent Round", untilRoundEnd: true),
        new ChallengeEffect("accent_callouts", "Callouts in an Accent", untilRoundEnd: false, seconds: 90),
        new ChallengeEffect("no_peeking_first", "No Peeking First", untilRoundEnd: true),
    };
}

/// <summary>
/// One-shot: starts <c>count</c> random effects at once, as if chat had voted for them (Double Trouble: two).
/// </summary>
public sealed class PickAndRunEffect : IEffect
{
    private readonly int _count;

    public PickAndRunEffect(string id, string name, int count)
    {
        Id = id;
        Name = name;
        _count = count;
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;

    public string? WhyUnavailable(EffectContext ctx) =>
        ctx.Director.Pick(_count).Count < _count ? "not enough other effects switched on" : null;

    public void Start(EffectContext ctx)
    {
        foreach (var fx in ctx.Director.Pick(_count)) ctx.Director.Run(fx.Id);
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>
/// Mystery Effect as a CS2 case opening on the overlay: the prize is an effect. Like the other cases the rarity is rolled
/// first with Valve's odds, then an effect of that rarity (<see cref="RarityOf"/>) that is switched on and can run; the
/// reel lands on it after CS2's timing and it starts as if chat had voted for it. The vote waits for both. Not gated
/// (the spin is just the overlay); the effect it starts is.
/// </summary>
public sealed class MysteryEffect : IEffect, IPerActivation, IDecidedEffect
{
    /// <summary>The nastiest ones: the case's gold tier.</summary>
    public static readonly IReadOnlySet<string> Gold = new HashSet<string>(StringComparer.Ordinal)
    {
        "reverse_controls", "mouse_swap", "inverted_mouse", "whos_behind_me", "tunnel_vision", "spin_cycle", "knife_only",
        "rage_quit",
    };

    /// <summary>How rare an effect is in the case: mild ones common, the worst ones gold.</summary>
    public static CaseRarity RarityOf(IEffect fx) =>
        Gold.Contains(fx.Id) ? CaseRarity.Gold : fx.Category switch
        {
            EffectCategory.Force or EffectCategory.Qte => CaseRarity.Red,
            EffectCategory.Mouse => CaseRarity.Pink,
            EffectCategory.Screen => CaseRarity.Purple,
            _ => CaseRarity.Blue, // blocks, sounds, challenges
        };

    private readonly CaseSpin _spin = new();
    private List<IEffect>? _reel;
    private bool _done;

    public string Id => "mystery_effect";
    public string Name => "Mystery Effect";
    public EffectCategory Category => EffectCategory.Meta;
    /// <summary>Only a cap: it ends as soon as the reel lands and the prize has started.</summary>
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(12);

    public string? WhyUnavailable(EffectContext ctx) => ctx.Director.Pick(1).Count == 0 ? "no other effect to run" : null;

    public void ResetActivation() { _spin.Reset(); _reel = null; _done = false; _pause = null; }

    /// <summary>A random effect of the rarity, else of the nearest rarity that has one (lower first).</summary>
    private static IEffect Of(EffectContext ctx, IReadOnlyList<IEffect> pool, CaseRarity rarity)
    {
        for (int d = 0; d <= 4; d++)
            foreach (var r in new[] { rarity - d, rarity + d })
            {
                if (r < CaseRarity.Blue || r > CaseRarity.Gold) continue;
                var tier = pool.Where(fx => RarityOf(fx) == r).ToList();
                if (tier.Count > 0) return tier[ctx.Rng.Next(tier.Count)];
            }
        return pool[ctx.Rng.Next(pool.Count)];
    }

    public void Start(EffectContext ctx)
    {
        if (_reel is not null || _done) return;
        var pool = ctx.Director.Pick(int.MaxValue);
        if (pool.Count == 0) { _done = true; return; }
        _reel = CaseReel.Build(ctx.Rng, Of(ctx, pool, CaseOdds.Roll(ctx.Rng)), r => Of(ctx, pool, r));
        _spin.Begin();
        var w = _reel[CaseReel.Distance];
        ctx.Case.Show(new CaseView(Id, Name, _reel.Select(fx => new CaseItem(fx.Name, RarityOf(fx))).ToList(), RarityOf(w), w.Name));
        ctx.Sounds.Play(CaseReel.SpinSound);
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Decided(EffectContext ctx) { }

    /// <summary>
    /// A sound prize waits this long after the landing, so it doesn't start on top of the reveal sound's hit.
    /// Other prizes start on the landing.
    /// </summary>
    public static readonly TimeSpan SoundPause = TimeSpan.FromSeconds(1.6);

    /// <summary>Prizes that are a sound: they would clash with the reveal sound.</summary>
    public static bool IsSound(IEffect fx) => fx.Category == EffectCategory.Audio;

    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (_reel is null || _done) return;
        var w = _reel[CaseReel.Distance];
        if (_pause is { } left)
        {
            left -= dt;
            if (left > TimeSpan.Zero) { _pause = left; return; }
            _pause = null;
            RunPrize(ctx, w);
            return;
        }
        if (!_spin.Advance(dt).LandedNow) return;
        ctx.Sounds.Play(CaseReel.RevealSound(RarityOf(w)));
        if (IsSound(w)) { _pause = SoundPause; return; }
        RunPrize(ctx, w);
    }

    private TimeSpan? _pause;

    private void RunPrize(EffectContext ctx, IEffect w)
    {
        _done = true;
        if (ctx.Director.Run(w.Id) is ActivationResult.Started or ActivationResult.Queued) return;
        // It can't run any more (switched off or unavailable during the spin): something else, so chat still gets one.
        if (ctx.Director.Pick(1) is [var other]) ctx.Director.Run(other.Id);
    }

    public bool Finished(EffectContext ctx) => _done;

    public void Stop(EffectContext ctx)
    {
        if (_spin.Spinning) { _spin.Interrupt(); ctx.Case.Clear(Id); } // stopped mid-spin (stop all, panic)
        _done = true;
    }
}

/// <summary>One-shot: the next effect chat votes for (one with a duration) runs twice as long.</summary>
public sealed class OvertimeEffect : IEffect
{
    public const double Factor = 2;
    public string Id => "overtime";
    public string Name => "Overtime";
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.Zero;
    public string? WhyUnavailable(EffectContext ctx) => null;
    public void Start(EffectContext ctx) => ctx.Director.StretchNextVoted(Factor);
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
}

/// <summary>
/// Starts a random effect (one with a duration that runs in live play) that lasts until the streamer gets a kill, at
/// most <see cref="MaxSeconds"/>. Kills come from GSI's round_kills; a new round (fewer kills) moves the baseline.
/// Ends with the inner effect if that one ends first.
/// </summary>
public sealed class KillToCleanseEffect : IEffect, IPerActivation, IDecidedEffect
{
    public const double MaxSeconds = 90;
    private string? _inner;
    private int? _kills;
    private bool _done;

    public string Id => "kill_to_cleanse";
    public string Name => "Kill to Cleanse";
    public EffectCategory Category => EffectCategory.Meta;
    public TimeSpan DefaultDuration => TimeSpan.FromSeconds(MaxSeconds);

    /// <summary>What it may pick: effects with a duration, run in live play, not ending on their own terms.</summary>
    public static bool Suits(IEffect fx) =>
        fx.DefaultDuration > TimeSpan.Zero && fx.Phase == EffectPhase.Live && fx is not IDecidedEffect;

    public string? WhyUnavailable(EffectContext ctx) =>
        ctx.Director.Pick(1, Suits).Count == 0 ? "no other effect to run" : null;

    public void ResetActivation() { _inner = null; _kills = null; _done = false; }

    public void Start(EffectContext ctx)
    {
        if (_inner is not null || _done) return;
        _kills = ctx.Game().RoundKills;
        var pick = ctx.Director.Pick(1, Suits);
        if (pick.Count == 0) { _done = true; return; }
        _inner = pick[0].Id;
        var r = ctx.Director.Run(_inner, TimeSpan.FromSeconds(MaxSeconds));
        if (r is not (ActivationResult.Started or ActivationResult.Queued)) _done = true;
    }

    public void Tick(EffectContext ctx, TimeSpan dt) { }

    public void Decided(EffectContext ctx) { }

    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (_inner is null || _done) return;
        if (!ctx.Director.IsActive(_inner)) { _done = true; return; }
        var kills = ctx.Game().RoundKills;
        if (kills is null) return;
        if (_kills is null || kills < _kills) { _kills = kills; return; } // first reading, or a new round
        if (kills > _kills)
        {
            _done = true;
            ctx.Director.End(_inner);
        }
    }

    public bool Finished(EffectContext ctx) => _done;

    public void Stop(EffectContext ctx)
    {
        if (_inner is not null) ctx.Director.End(_inner);
        _done = true;
    }
}

/// <summary>
/// A task for the streamer, shown on the overlay with the running effects; nothing changes in the game. With
/// <c>untilRoundEnd</c> it lasts until the current round ends (the next one if voted between rounds), at most the
/// duration; otherwise for the duration.
/// </summary>
public sealed class ChallengeEffect : IEffect, IPerActivation, IDecidedEffect
{
    private readonly bool _untilRoundEnd;
    private bool _sawLive, _over;

    public ChallengeEffect(string id, string name, bool untilRoundEnd, double seconds = 120)
    {
        Id = id;
        Name = name;
        _untilRoundEnd = untilRoundEnd;
        DefaultDuration = TimeSpan.FromSeconds(seconds);
    }

    public string Id { get; }
    public string Name { get; }
    public EffectCategory Category => EffectCategory.Challenge;
    public TimeSpan DefaultDuration { get; }

    public string? WhyUnavailable(EffectContext ctx) => null;
    public void ResetActivation() { _sawLive = _over = false; }
    public void Start(EffectContext ctx) { }
    public void Tick(EffectContext ctx, TimeSpan dt) { }
    public void Stop(EffectContext ctx) { }
    public void Decided(EffectContext ctx) { }

    public void TickDecided(EffectContext ctx, TimeSpan dt)
    {
        if (!_untilRoundEnd) return;
        var phase = ctx.Game().RoundPhase;
        if (phase == "live") _sawLive = true;
        else if (_sawLive && phase is "over" or "freezetime") _over = true;
    }

    public bool Finished(EffectContext ctx) => _over;
}
