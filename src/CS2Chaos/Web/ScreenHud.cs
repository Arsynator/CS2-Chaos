using CS2Chaos.Effects;

namespace CS2Chaos.Web;

/// <summary>
/// One screen layer as the overlay and the game window see it. <see cref="Key"/> changes whenever the picture changes
/// (a new showing or a new step), <see cref="Elapsed"/> drives the fade (<see cref="ScreenLook.Alpha"/>).
/// </summary>
public sealed record ScreenDto(string Key, string Id, string Kind, int Seed, int Step, double Elapsed)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public ScreenKind KindValue => Enum.Parse<ScreenKind>(Kind);
}

/// <summary>The current screen layers, oldest first (drawn bottom to top).</summary>
public sealed class ScreenHud : IScreenHud
{
    private sealed class Layer
    {
        public required string Id;
        public required ScreenKind Kind;
        public int Seed, Step, Serial;
        public DateTime Shown;
    }

    private readonly Func<DateTime> _utcNow;
    private readonly object _lock = new();
    private readonly List<Layer> _layers = new();
    private int _serial;

    public ScreenHud(Func<DateTime> utcNow) => _utcNow = utcNow;

    public void Show(string id, ScreenKind kind, int seed, int step = 0)
    {
        lock (_lock)
        {
            _layers.RemoveAll(l => l.Id == id);
            _layers.Add(new Layer { Id = id, Kind = kind, Seed = seed, Step = step, Serial = ++_serial, Shown = _utcNow() });
        }
    }

    public void SetStep(string id, int step)
    {
        lock (_lock)
        {
            if (_layers.FirstOrDefault(l => l.Id == id) is { } l) l.Step = step;
        }
    }

    public void Clear(string id)
    {
        lock (_lock) _layers.RemoveAll(l => l.Id == id);
    }

    public IReadOnlyList<ScreenDto> Snapshot()
    {
        lock (_lock)
        {
            var now = _utcNow();
            return _layers.Select(l => new ScreenDto($"{l.Id}-{l.Serial}-{l.Step}", l.Id, l.Kind.ToString(), l.Seed, l.Step,
                Math.Max(0, (now - l.Shown).TotalSeconds))).ToList();
        }
    }
}
