namespace CS2Chaos.Effects;

public enum ActivationResult { Started, Queued, Unavailable, UnknownId }

public sealed record ActiveEffectView(string Id, string Name, double SecondsLeft, double TotalSeconds, bool Paused, string? Note = null);

/// <summary>An effect with a short status line for the overlay's active list ("Bought", "Out of grenades").</summary>
public interface IEffectNote
{
    string? Note { get; }
}

public sealed class EffectEngine
{
    private sealed class Entry
    {
        public required IEffect Fx;
        public double Left;
        public double Total;
        public bool FromVote;
        public bool Running;
        public bool EverStarted;
    }

    /// <summary>A queued (never started) gated effect is dropped once the game state is older than this.</summary>
    public static readonly TimeSpan QueuedStaleAfter = TimeSpan.FromSeconds(60);

    private readonly EffectCatalog _catalog;
    private readonly EffectContext _ctx;
    private readonly Func<EffectPhase, bool> _gateOpen;
    private readonly Func<DateTime> _utcNow;
    private readonly object _lock = new();
    private readonly List<Entry> _entries = new();
    private double _nextVotedFactor = 1;
    private string? _lastRunId;

    /// <summary>The last effect activated that isn't a rule about other effects (Instant Replay).</summary>
    public string? LastRunId { get { lock (_lock) return _lastRunId; } }

    public EffectEngine(EffectCatalog catalog, EffectContext ctx, Func<EffectPhase, bool> gateOpen, Func<DateTime>? utcNow = null)
    {
        _catalog = catalog;
        _ctx = ctx;
        _gateOpen = gateOpen;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public event Action<string>? Error;

    public bool VotedEffectPending
    {
        // A BuyTime winner that has not started waits for the next freezetime without holding up voting.
        get { lock (_lock) return _entries.Any(e => e.FromVote && !(e.Fx.Phase == EffectPhase.BuyTime && !e.EverStarted)); }
    }

    public ActivationResult Activate(string id, TimeSpan duration, bool fromVote)
    {
        var errors = new List<string>();
        ActivationResult result;
        lock (_lock)
        {
            result = ActivateLocked(id, duration, fromVote, errors);
        }
        Raise(errors);
        return result;
    }

    private ActivationResult ActivateLocked(string id, TimeSpan duration, bool fromVote, List<string> errors)
    {
        var fx = _catalog.Get(id);
        if (fx is null) return ActivationResult.UnknownId;
        var result = ActivateFound(fx, duration, fromVote, errors);
        if ((result is ActivationResult.Started or ActivationResult.Queued) && fx.Category != EffectCategory.Meta) _lastRunId = fx.Id;
        return result;
    }

    private ActivationResult ActivateFound(IEffect fx, TimeSpan duration, bool fromVote, List<string> errors)
    {
        string? reason;
        try { reason = fx.WhyUnavailable(_ctx); }
        catch (Exception ex)
        {
            errors.Add($"{fx.Name}: {ex.Message}");
            return ActivationResult.Unavailable;
        }
        if (reason is not null) return ActivationResult.Unavailable;

        var gated = fx.Category.IsGated();
        var effective = duration > TimeSpan.Zero ? duration : fx.DefaultDuration;
        if (fromVote && _nextVotedFactor > 1 && effective > TimeSpan.Zero)
        {
            effective *= _nextVotedFactor; // Overtime: the next voted effect with a duration runs longer
            _nextVotedFactor = 1;
        }

        // One-shot: Start then Stop immediately, never tracked.
        if (effective <= TimeSpan.Zero && !gated)
        {
            try { fx.Start(_ctx); }
            catch (Exception ex) { errors.Add($"{fx.Name}: {ex.Message}"); }
            try { fx.Stop(_ctx); }
            catch (Exception ex) { errors.Add($"{fx.Name}: {ex.Message}"); }
            return ActivationResult.Started;
        }
        if (effective <= TimeSpan.Zero) effective = TimeSpan.FromSeconds(1); // gated effects always need a duration

        var secs = effective.TotalSeconds;
        var existing = _entries.FirstOrDefault(e => e.Fx.Id == fx.Id);
        if (existing is not null)
        {
            existing.Left = Math.Max(existing.Left, secs);
            existing.Total = Math.Max(existing.Total, secs);
            existing.FromVote |= fromVote;
            return existing.Running ? ActivationResult.Started : ActivationResult.Queued;
        }

        var entry = new Entry { Fx = fx, Left = secs, Total = secs, FromVote = fromVote };
        if (fx is IPerActivation pa)
        {
            try { pa.ResetActivation(); }
            catch (Exception ex) { errors.Add($"{fx.Name}: {ex.Message}"); }
        }
        if (fx is IDecidedEffect de)
        {
            try { de.Decided(_ctx); }
            catch (Exception ex) { errors.Add($"{fx.Name}: {ex.Message}"); }
        }
        if (gated && !_gateOpen(fx.Phase))
        {
            _entries.Add(entry);
            return ActivationResult.Queued;
        }

        if (!TryStart(entry, errors)) return ActivationResult.Unavailable;
        _entries.Add(entry);
        return ActivationResult.Started;
    }

    private static string? SafeNote(IEffectNote n)
    {
        try { return n.Note; }
        catch { return null; }
    }

    public void Tick(TimeSpan dt)
    {
        var errors = new List<string>();
        lock (_lock)
        {
            var game = _ctx.Game();
            bool gameOver = game.MapPhase == "gameover";
            // No GSI for a long time (left the match before gameover, CS2 closed): a queued voted effect
            // would stall voting forever.
            bool gameStale = _utcNow() - game.ReceivedUtc > QueuedStaleAfter;

            foreach (var entry in _entries.ToList())
            {
                var gated = entry.Fx.Category.IsGated();

                if (entry.Fx is IDecidedEffect de)
                {
                    try
                    {
                        de.TickDecided(_ctx, dt);
                        if (de.Finished(_ctx))
                        {
                            Remove(entry, errors);
                            continue;
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{entry.Fx.Name}: {ex.Message}");
                        Remove(entry, errors, alreadyFailed: true);
                        continue;
                    }
                }

                if (gated && (gameOver || (gameStale && !entry.EverStarted)))
                {
                    Remove(entry, errors);
                    continue;
                }

                if (gated && !_gateOpen(entry.Fx.Phase))
                {
                    if (entry.Running)
                    {
                        entry.Running = false;
                        if (!TryStop(entry, errors)) _entries.Remove(entry);
                    }
                    continue;
                }

                if (!entry.Running && entry.Fx is IWaitsForTurn w)
                {
                    bool canStart;
                    try { canStart = w.CanStartNow(_ctx); }
                    catch (Exception ex)
                    {
                        errors.Add($"{entry.Fx.Name}: {ex.Message}");
                        Remove(entry, errors, alreadyFailed: true);
                        continue;
                    }
                    if (!canStart) continue; // another effect has what it needs: wait, without losing time
                }

                if (!entry.Running && !TryStart(entry, errors))
                {
                    _entries.Remove(entry);
                    continue;
                }

                try { entry.Fx.Tick(_ctx, dt); }
                catch (Exception ex)
                {
                    errors.Add($"{entry.Fx.Name}: {ex.Message}");
                    Remove(entry, errors, alreadyFailed: true);
                    continue;
                }

                entry.Left -= dt.TotalSeconds;
                if (entry.Left <= 0) Remove(entry, errors);
            }
        }
        Raise(errors);
    }

    public void StopAll()
    {
        var errors = new List<string>();
        lock (_lock)
        {
            foreach (var entry in _entries.ToList()) Remove(entry, errors);
        }
        Raise(errors);
    }

    /// <summary>The next voted effect that has a duration runs <paramref name="factor"/> times as long (Overtime).</summary>
    public void StretchNextVoted(double factor)
    {
        lock (_lock) _nextVotedFactor = Math.Max(_nextVotedFactor, factor);
    }

    /// <summary>The stretch still waiting for a voted effect (1 = none).</summary>
    public double NextVotedFactor { get { lock (_lock) return _nextVotedFactor; } }

    public bool IsActive(string id)
    {
        lock (_lock) return _entries.Any(e => e.Fx.Id == id);
    }

    /// <summary>Ids of every entry, running or waiting.</summary>
    public IReadOnlyList<string> ActiveIds()
    {
        lock (_lock) return _entries.Select(e => e.Fx.Id).ToList();
    }

    /// <summary>
    /// Ends one effect now (stopped if it was running). Effects may call this from their own Start/Tick/Stop: the
    /// engine's lock is re-entrant and every loop walks a copy of the entries.
    /// </summary>
    public void End(string id)
    {
        var errors = new List<string>();
        lock (_lock)
        {
            if (_entries.FirstOrDefault(e => e.Fx.Id == id) is { } entry) Remove(entry, errors);
        }
        Raise(errors);
    }

    public IReadOnlyList<ActiveEffectView> Snapshot()
    {
        lock (_lock)
        {
            return _entries
                .Select(e => new ActiveEffectView(e.Fx.Id, e.Fx.Name, Math.Max(0, e.Left), e.Total, !e.Running,
                    e.Fx is IEffectNote n ? SafeNote(n) : null))
                .ToList();
        }
    }

    private bool TryStart(Entry entry, List<string> errors)
    {
        try
        {
            entry.Running = true; // so a failed Start still gets its one Stop attempt
            entry.Fx.Start(_ctx);
            entry.EverStarted = true;
            return true;
        }
        catch (Exception ex)
        {
            errors.Add($"{entry.Fx.Name}: {ex.Message}");
            entry.Running = false;
            try { entry.Fx.Stop(_ctx); } catch { /* already reporting */ }
            return false;
        }
    }

    private bool TryStop(Entry entry, List<string> errors)
    {
        try { entry.Fx.Stop(_ctx); return true; }
        catch (Exception ex)
        {
            errors.Add($"{entry.Fx.Name}: {ex.Message}");
            return false;
        }
    }

    /// <summary>Removes the entry, stopping it first if it was running (Stop attempted once).</summary>
    private void Remove(Entry entry, List<string> errors, bool alreadyFailed = false)
    {
        _entries.Remove(entry);
        var wasRunning = entry.Running;
        entry.Running = false;
        if (!wasRunning) return;
        try { entry.Fx.Stop(_ctx); }
        catch (Exception ex)
        {
            if (!alreadyFailed) errors.Add($"{entry.Fx.Name}: {ex.Message}");
        }
    }

    private void Raise(List<string> errors)
    {
        foreach (var msg in errors)
        {
            try { Error?.Invoke(msg); } catch { /* a bad subscriber must not break the engine */ }
        }
    }
}
