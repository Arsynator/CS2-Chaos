using CS2Chaos.Effects;

namespace CS2Chaos.Web;

/// <summary>One reel item on the overlay: its label and rarity key ("blue" ... "gold").</summary>
public sealed record CaseItemDto(string Label, string Rarity);

/// <summary>
/// The case opening the overlay shows: the reel (winner at <see cref="Winner"/>), how long it has been spinning and the
/// timeline knots, so the overlay moves the reel exactly as the game side counts it (<see cref="CaseReel"/>).
/// <see cref="Key"/> changes with every new spin.
/// </summary>
public sealed record CaseDto(
    string Key,
    string Title,
    IReadOnlyList<CaseItemDto> Items,
    int Winner,
    string WinnerRarity,
    string Result,
    double Elapsed,
    string? Note,
    double SpinSeconds,
    IReadOnlyList<double> KnotTimes,
    IReadOnlyList<double> KnotPositions);

/// <summary>
/// The overlay's case HUD: the latest <see cref="ICaseHud.Show"/> is shown from that moment for the spin plus
/// <see cref="HoldSeconds"/> of result; <see cref="ICaseHud.Clear"/> (a pause mid-spin) removes it at once.
/// </summary>
public sealed class CaseHud : ICaseHud
{
    public const double HoldSeconds = 4;
    /// <summary>A pin never outlives this (an activation dropped before it could unpin).</summary>
    public const double MaxPinSeconds = 240;

    private readonly Func<DateTime> _utcNow;
    private readonly object _lock = new();
    private CaseView? _view;
    private DateTime _start;
    private int _serial;
    private bool _pinned;
    private string? _note;
    private DateTime? _unpinned;

    public CaseHud(Func<DateTime> utcNow) => _utcNow = utcNow;

    public void Show(CaseView view)
    {
        lock (_lock)
        {
            _view = view;
            _start = _utcNow();
            _serial++;
            _pinned = false;
            _note = null;
            _unpinned = null;
        }
    }

    public void Clear(string id)
    {
        lock (_lock)
            if (_view?.Id == id) _view = null;
    }

    public void Pin(string id, string note)
    {
        lock (_lock)
        {
            if (_view?.Id != id) return;
            _pinned = true;
            _note = note;
            _unpinned = null;
        }
    }

    public void Unpin(string id, string note)
    {
        lock (_lock)
        {
            if (_view?.Id != id) return;
            _pinned = false;
            _note = note;
            _unpinned = _utcNow();
        }
    }

    public CaseDto? Snapshot()
    {
        lock (_lock)
        {
            if (_view is not { } v) return null;
            var now = _utcNow();
            var elapsed = (now - _start).TotalSeconds;
            bool expired = _pinned
                ? elapsed > MaxPinSeconds
                : elapsed > CaseReel.SpinSeconds + HoldSeconds && (_unpinned is not { } u || (now - u).TotalSeconds > HoldSeconds);
            if (expired)
            {
                _view = null;
                return null;
            }
            return new CaseDto(v.Id + "#" + _serial, v.Title,
                v.Items.Select(i => new CaseItemDto(i.Label, CaseOdds.Key(i.Rarity))).ToList(),
                CaseReel.Distance, CaseOdds.Key(v.WinnerRarity), v.Result, Math.Max(0, elapsed), _note,
                CaseReel.SpinSeconds, CaseReel.Knots.Select(k => k.T).ToList(), CaseReel.Knots.Select(k => k.Pos).ToList());
        }
    }
}
