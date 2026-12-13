using CS2Chaos.Core;
using CS2Chaos.Effects;
using CS2Chaos.Twitch;

namespace CS2Chaos.Voting;

public enum VotePhase { Paused, Voting, Waiting, Cooldown }

public sealed record VoteOptionView(int Number, string Id, string Name, int Votes, int Percent);

public sealed record VoteView(
    VotePhase Phase,
    double SecondsLeft,
    IReadOnlyList<VoteOptionView> Options,
    string? LastWinnerName,
    string? PausedReason);

public sealed class VoteManager
{
    private const int MaxOptions = 4;

    private readonly EffectCatalog _catalog;
    private readonly EffectEngine _engine;
    private readonly EffectContext _ctx;
    private readonly Func<AppSettings> _settings;
    private readonly Func<bool> _gatedAllowed;
    private readonly Random _rng;
    private readonly object _lock = new();

    private VotePhase _phase = VotePhase.Paused;
    private string? _pausedReason;
    private double _left;
    private List<IEffect> _options = new();
    private VoteTally _tally = new(0);
    private string? _lastWinnerId;
    private string? _lastWinnerName;
    private double _retry;
    /// <summary>Double Down: the winner to run once more when it has ended.</summary>
    private string? _repeatId;
    private TimeSpan _repeatDuration;

    public VoteManager(EffectCatalog catalog, EffectEngine engine, EffectContext ctx,
        Func<AppSettings> settings, Func<bool> gatedAllowed, Random rng)
    {
        _catalog = catalog;
        _engine = engine;
        _ctx = ctx;
        _settings = settings;
        _gatedAllowed = gatedAllowed;
        _rng = rng;
    }

    public void Start()
    {
        lock (_lock) BeginVoting();
    }

    public void Pause()
    {
        lock (_lock)
        {
            _phase = VotePhase.Paused;
            _pausedReason = null;
            _left = 0;
        }
    }

    public void Skip()
    {
        lock (_lock)
        {
            if (_phase is VotePhase.Voting or VotePhase.Waiting or VotePhase.Cooldown) BeginVoting();
        }
    }

    public void OnChat(ChatMessage m)
    {
        lock (_lock)
        {
            if (_phase != VotePhase.Voting) return;
            var n = VoteParser.Parse(m.Text, _options.Count);
            if (n is not null) _tally.Cast(m.User, n.Value);
        }
    }

    public void Tick(TimeSpan dt)
    {
        lock (_lock)
        {
            if (_repeatId is { } again && !_engine.IsActive(again))
            {
                _repeatId = null;
                try { _engine.Activate(again, _repeatDuration, fromVote: true); } catch { /* reported by the engine */ }
            }
            switch (_phase)
            {
                case VotePhase.Voting:
                    _left -= dt.TotalSeconds;
                    if (_left <= 0) Resolve();
                    break;
                case VotePhase.Waiting:
                    if (!_engine.VotedEffectPending) BeginCooldown();
                    break;
                case VotePhase.Cooldown:
                    _left -= dt.TotalSeconds;
                    if (_left <= 0) BeginVoting();
                    break;
                case VotePhase.Paused:
                    if (_pausedReason is null) break; // user pause: stay paused
                    _retry += dt.TotalSeconds;
                    if (_retry >= 1.0)
                    {
                        _retry = 0;
                        BeginVoting();
                    }
                    break;
            }
        }
    }

    public VoteView Snapshot()
    {
        lock (_lock)
        {
            var total = _tally.Total;
            var opts = new List<VoteOptionView>();
            for (var i = 0; i < _options.Count; i++)
            {
                var votes = _tally.Counts[i];
                var pct = total == 0 ? 0 : (int)Math.Round(100.0 * votes / total, MidpointRounding.AwayFromZero);
                opts.Add(new VoteOptionView(i + 1, _options[i].Id, _options[i].Name, votes, pct));
            }
            var secs = _phase is VotePhase.Voting or VotePhase.Cooldown ? Math.Max(0, _left) : 0;
            return new VoteView(_phase, secs, opts, _lastWinnerName, _phase == VotePhase.Paused ? _pausedReason : null);
        }
    }

    private void BeginVoting()
    {
        _retry = 0;
        // Chat Picks the Gun: this vote is between its weapons (when they can be bought now).
        if (_ctx.Votes.GunVote)
        {
            var guns = VoteModifiers.Guns.Select(g => _catalog.Get("gun_" + g.Buy)).OfType<IEffect>()
                .Where(fx => _gatedAllowed() && Available(fx)).ToList();
            if (guns.Count >= 2)
            {
                _ctx.Votes.TakeGunVote();
                _options = guns;
                _tally = new VoteTally(guns.Count);
                _phase = VotePhase.Voting;
                _pausedReason = null;
                _left = Math.Max(0, _settings().VoteSeconds);
                return;
            }
        }
        var pool = BuildPool(excludeLast: true);
        if (pool.Count < 2) pool = BuildPool(excludeLast: false);
        if (pool.Count < 2)
        {
            _phase = VotePhase.Paused;
            _pausedReason = "not enough available effects";
            _left = 0;
            _options = new();
            _tally = new VoteTally(0);
            return;
        }

        // Partial Fisher-Yates draw of up to 4 distinct effects.
        var take = Math.Min(MaxOptions, pool.Count);
        for (var i = 0; i < take; i++)
        {
            var j = i + _rng.Next(pool.Count - i);
            (pool[i], pool[j]) = (pool[j], pool[i]);
        }
        _options = pool.GetRange(0, take);
        _tally = new VoteTally(take);
        _phase = VotePhase.Voting;
        _pausedReason = null;
        _left = Math.Max(0, _settings().VoteSeconds);
    }

    private List<IEffect> BuildPool(bool excludeLast) =>
        EffectPool.Eligible(_catalog, _settings(), _gatedAllowed(), _ctx)
            .Where(fx => !(excludeLast && fx.Id == _lastWinnerId) && !_engine.IsActive(fx.Id)).ToList(); // running ones aren't offered again

    private bool Available(IEffect fx)
    {
        try { return fx.WhyUnavailable(_ctx) is null; }
        catch { return false; }
    }

    private TimeSpan DurationOf(IEffect fx)
    {
        if (fx.DefaultDuration == TimeSpan.Zero) return TimeSpan.Zero;
        if (_settings().Effects.TryGetValue(fx.Id, out var s) && s.DurationSeconds is { } d) return TimeSpan.FromSeconds(d);
        return fx.DefaultDuration;
    }

    /// <summary>The option with the most votes after the winner (ties: the first); with no votes, another random option.</summary>
    private int RunnerUp(int winner)
    {
        var counts = _tally.Counts;
        int best = -1;
        for (int i = 0; i < _options.Count; i++)
            if (i != winner && (best < 0 || counts[i] > counts[best])) best = i;
        if (best >= 0 && counts[best] == 0)
        {
            var others = Enumerable.Range(0, _options.Count).Where(i => i != winner).ToList();
            best = others[_rng.Next(others.Count)];
        }
        return best;
    }

    private void Resolve()
    {
        int index = _tally.PickWinner(_rng) - 1;
        var winner = _options[index];
        _lastWinnerId = winner.Id;
        _lastWinnerName = winner.Name;
        // Taken before the winner runs: a Hydra or Double Down that wins now is for the next vote.
        bool hydra = _ctx.Votes.TakeHydra();
        bool doubleDown = _ctx.Votes.TakeDoubleDown();

        var duration = DurationOf(winner);
        ActivationResult result;
        try { result = _engine.Activate(winner.Id, duration, fromVote: true); }
        catch { result = ActivationResult.Unavailable; }
        if (doubleDown && (result is ActivationResult.Started or ActivationResult.Queued))
        {
            _repeatId = winner.Id;
            _repeatDuration = duration;
        }
        if (hydra && _options.Count > 1 && RunnerUp(index) is var second and >= 0)
        {
            var other = _options[second];
            _lastWinnerName = $"{winner.Name} + {other.Name}";
            try { _engine.Activate(other.Id, DurationOf(other), fromVote: true); } catch { /* reported by the engine */ }
        }
        // Chaining (the default): the break starts now and the next vote runs while the effect still does.
        if ((result is ActivationResult.Started or ActivationResult.Queued) && _settings().WaitForEffects) _phase = VotePhase.Waiting;
        else BeginCooldown();
        if (_phase == VotePhase.Waiting) _left = 0;
    }

    private void BeginCooldown()
    {
        _phase = VotePhase.Cooldown;
        _left = Math.Max(0, _settings().CooldownSeconds);
    }
}
