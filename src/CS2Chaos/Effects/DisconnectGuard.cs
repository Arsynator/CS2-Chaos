using CS2Chaos.Gsi;

namespace CS2Chaos.Effects;

/// <summary>Decides whether a disconnect effect may leave the match now (see <see cref="DisconnectGuard"/>).</summary>
public interface IDisconnectGuard
{
    /// <summary>Null when a disconnect is safe now; otherwise why not.</summary>
    string? WhyNot();
    /// <summary>A disconnect was just sent.</summary>
    void Disconnected();
}

public sealed class NoDisconnectGuard : IDisconnectGuard
{
    public static readonly NoDisconnectGuard Instance = new();
    public string? WhyNot() => null;
    public void Disconnected() { }
}

/// <summary>
/// Keeps the disconnect effects from earning an abandon cooldown. Leaving a competitive, Premier or Wingman match is an
/// abandon unless you reconnect within a few minutes (Valve gives no exact number; about 3 minutes is the safe
/// assumption), and the cooldowns escalate: 30 min, 2 h, 24 h, 7 days. So in those modes it:
/// <list type="bullet">
/// <item>allows at most <c>MaxDisconnectsPerMatch</c> disconnects per match (0 = never, -1 = no limit: the safeguard is off and only the reconnect reminder is left);</item>
/// <item>never disconnects when either team is within <see cref="SafeRounds"/> rounds of winning, or in overtime: the
/// match could end before you are back, and that counts as an abandon;</item>
/// <item>never disconnects again until you are back in the match;</item>
/// <item>shows a reconnect countdown (<see cref="ReminderSeconds"/>, with a margin before the ~3 minutes) over the
/// game and on the overlay until you are back.</item>
/// </list>
/// Casual, Deathmatch, Arms Race and the other unranked modes have no abandon penalty: no limits there. An unknown
/// mode counts as ranked.
/// </summary>
public sealed class DisconnectGuard : IDisconnectGuard
{
    public const string LayerId = "disconnect_guard";
    public const int ReminderSeconds = 150;
    public const int SafeRounds = 2;

    public static readonly IReadOnlySet<string> Unranked = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "casual", "deathmatch", "gungameprogressive", "gungametrbomb", "training", "custom", "cooperative",
        "coopmission", "survival", "retakes",
    };

    private readonly Func<GameState> _game;
    private readonly Func<int> _maxPerMatch;
    private readonly IScreenHud _screen;
    private readonly object _lock = new();

    private string? _match;
    private int _lastTotal = -1;
    private int _count;
    private bool _away, _sawMenu;
    private double _awayFor;
    private int _shownStep = -1;

    public DisconnectGuard(Func<GameState> game, Func<int> maxPerMatch, IScreenHud screen)
    {
        _game = game;
        _maxPerMatch = maxPerMatch;
        _screen = screen;
    }

    public static bool IsRanked(string? mode) => mode is null || !Unranked.Contains(mode);

    /// <summary>Rounds a team needs to win the match in this mode (MR24 competitive / Premier, MR16 Wingman).</summary>
    public static int WinScore(string? mode) => string.Equals(mode, "scrimcomp2v2", StringComparison.OrdinalIgnoreCase) ? 9 : 13;

    /// <summary>Disconnects in the current match so far.</summary>
    public int Count { get { lock (_lock) return _count; } }

    /// <summary>Waiting for the streamer to reconnect.</summary>
    public bool Away { get { lock (_lock) return _away; } }

    public string? WhyNot()
    {
        lock (_lock)
        {
            var g = _game();
            Follow(g);
            int max = _maxPerMatch();
            // No limit: the streamer switched the safeguard off (the reconnect reminder still shows).
            if (max < 0) return g.MapName is null ? "not in a match" : null;
            if (_away) return "waiting for you to reconnect";
            if (g.MapName is null) return "not in a match";
            if (!IsRanked(g.Mode)) return null;
            if (max == 0) return "disconnects are off in ranked matches";
            if (_count >= max) return "already disconnected this match";
            if (g.MapPhase == "gameover") return "the match is over";
            int win = WinScore(g.Mode);
            int high = Math.Max(g.ScoreCt ?? 0, g.ScoreT ?? 0);
            if (high >= win - 1) return "overtime or match point";
            if (high >= win - SafeRounds) return "too close to the end of the match";
            return null;
        }
    }

    public void Disconnected()
    {
        lock (_lock)
        {
            var g = _game();
            Follow(g);
            if (!IsRanked(g.Mode)) return;
            _count++;
            _away = true;
            _sawMenu = false;
            _awayFor = 0;
            _shownStep = -1;
        }
    }

    /// <summary>Follows the match and runs the reconnect countdown. Call every app tick.</summary>
    public void Tick(TimeSpan dt)
    {
        lock (_lock)
        {
            var g = _game();
            Follow(g);
            if (!_away) return;
            _awayFor += dt.TotalSeconds;
            if (g.MapName is null) _sawMenu = true;
            bool back = _sawMenu && g.MapName is not null && g.MapName == _match;
            int left = (int)Math.Ceiling(ReminderSeconds - _awayFor);
            if (back || left <= 0)
            {
                _away = false;
                _shownStep = -1;
                _screen.Clear(LayerId);
                return;
            }
            if (left == _shownStep) return;
            if (_shownStep < 0) _screen.Show(LayerId, ScreenKind.Reconnect, 1, left);
            else _screen.SetStep(LayerId, left);
            _shownStep = left;
        }
    }

    /// <summary>A new match (other map, or the score went down) starts the count again.</summary>
    private void Follow(GameState g)
    {
        if (g.MapName is null) return;
        int total = (g.ScoreCt ?? 0) + (g.ScoreT ?? 0);
        if (g.MapName != _match || total < _lastTotal)
        {
            _count = 0;
            if (_away) { _away = false; _shownStep = -1; _screen.Clear(LayerId); } // another match: the reminder no longer applies
            _match = g.MapName;
        }
        _lastTotal = total;
    }
}
