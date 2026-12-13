namespace CS2Chaos.Effects;

/// <summary>
/// What the chat-and-voting effects change about the next vote, and the Shield. The meta effects set these, the vote
/// takes them when it resolves (or starts). Thread-safe.
/// </summary>
public sealed class VoteModifiers
{
    /// <summary>The weapons Chat Picks the Gun offers, by the buy command's name.</summary>
    public static readonly IReadOnlyList<(string Buy, string Name)> Guns = new[] { ("ak47", "AK-47"), ("awp", "AWP"), ("negev", "Negev") };

    private readonly object _lock = new();
    private bool _hydra, _doubleDown, _gunVote;
    private int _shields;

    /// <summary>Hydra: the next vote's runner-up runs too.</summary>
    public void SetHydra() { lock (_lock) _hydra = true; }
    /// <summary>Double Down: the next vote's winner runs a second time right after it ends.</summary>
    public void SetDoubleDown() { lock (_lock) _doubleDown = true; }
    /// <summary>Chat Picks the Gun: the next vote is between <see cref="Guns"/>.</summary>
    public void SetGunVote() { lock (_lock) _gunVote = true; }

    public bool Hydra { get { lock (_lock) return _hydra; } }
    public bool DoubleDown { get { lock (_lock) return _doubleDown; } }
    public bool GunVote { get { lock (_lock) return _gunVote; } }

    public bool TakeHydra() { lock (_lock) { var v = _hydra; _hydra = false; return v; } }
    public bool TakeDoubleDown() { lock (_lock) { var v = _doubleDown; _doubleDown = false; return v; } }
    public bool TakeGunVote() { lock (_lock) { var v = _gunVote; _gunVote = false; return v; } }

    /// <summary>Shields the streamer holds (Streamer's Shield).</summary>
    public int Shields { get { lock (_lock) return _shields; } }
    public void AddShield() { lock (_lock) _shields++; }
    public bool TakeShield() { lock (_lock) { if (_shields == 0) return false; _shields--; return true; } }

    /// <summary>Panic and Stop all: every pending change is dropped (shields are kept: they are the streamer's).</summary>
    public void ClearPending() { lock (_lock) _hydra = _doubleDown = _gunVote = false; }
}
