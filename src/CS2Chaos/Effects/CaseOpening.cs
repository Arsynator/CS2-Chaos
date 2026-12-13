namespace CS2Chaos.Effects;

// A CS2-style case opening shared by Cursed Crosshair, Sens Roulette and Mystery Buy. Like the real thing, the result
// is decided FIRST (with Valve's published odds) and the reel is built to land on it. The timing is CS2's own, from
// panorama/scripts/popups/popup_capability_decodable: the unlock sound and one ticker, the reel starts 2.1 s later
// (case lid animation), a ticker at each of Valve's 42 tick times as items pass the marker, the reveal 6 s after the
// reel started (sound events: container_weapon_open = case_unlock_01, container_weapon_ticker =
// csgo_ui_crate_item_scroll, ItemRevealRarity* = case_reveal_rare/mythical/legendary/ancient_01).

/// <summary>CS2 case rarities (Mil-Spec, Restricted, Classified, Covert, rare special item).</summary>
public enum CaseRarity { Blue, Purple, Pink, Red, Gold }

public static class CaseOdds
{
    /// <summary>Valve's published per-opening odds, in percent (normal, non-StatTrak).</summary>
    public static readonly IReadOnlyList<(CaseRarity Rarity, double Percent)> Table = new[]
    {
        (CaseRarity.Blue, 79.92327), (CaseRarity.Purple, 15.98465), (CaseRarity.Pink, 3.19693),
        (CaseRarity.Red, 0.63939), (CaseRarity.Gold, 0.25575),
    };

    public static CaseRarity Roll(Random rng)
    {
        var total = Table.Sum(t => t.Percent);
        var x = rng.NextDouble() * total;
        foreach (var (r, p) in Table)
        {
            if (x < p) return r;
            x -= p;
        }
        return CaseRarity.Blue;
    }

    /// <summary>The rarity colour as r, g, b (0-255).</summary>
    public static (int R, int G, int B) Color(CaseRarity r) => r switch
    {
        CaseRarity.Blue => (75, 105, 255),
        CaseRarity.Purple => (136, 71, 255),
        CaseRarity.Pink => (211, 44, 230),
        CaseRarity.Red => (235, 75, 75),
        _ => (228, 174, 57),
    };

    /// <summary>"blue" ... "gold": the overlay's and the sound files' name for the rarity.</summary>
    public static string Key(CaseRarity r) => r.ToString().ToLowerInvariant();
}

/// <summary>
/// The reel timeline: CS2's tick times. Item k + 1 comes under the marker at <see cref="Lead"/> + tick k (position
/// k + 0.5, items moved past the marker), the reel moves linearly between ticks, and the winner (item
/// <see cref="Distance"/>) stops <see cref="LandOffset"/> past centre at <see cref="SpinSeconds"/>.
/// The overlay animates through <see cref="Knots"/>, so ticks, picture and game line up.
/// </summary>
public static class CaseReel
{
    /// <summary>CS2: case lid animation (2.0 s) + 0.1 s before the reel scrolls.</summary>
    public const double Lead = 2.1;

    /// <summary>Valve's _TickSoundIntervals (seconds after the reel starts), sorted.</summary>
    public static readonly IReadOnlyList<double> Ticks = new[]
    {
        0.000, 0.063, 0.125, 0.188, 0.250, 0.313, 0.375, 0.438, 0.500, 0.563, 0.625, 0.688, 0.750, 0.813, 0.875,
        0.938, 1.000, 1.063, 1.125, 1.188, 1.250, 1.313, 1.351, 1.375, 1.483, 1.620, 1.701, 1.786, 1.872, 2.003,
        2.154, 2.313, 2.466, 2.615, 2.773, 2.941, 3.104, 3.339, 3.630, 3.953, 4.385, 5.004,
    };

    /// <summary>CS2 reveals the item 6 s after the reel starts.</summary>
    public const double SpinSeconds = Lead + 6.0;
    /// <summary>Index of the winner: one item per tick.</summary>
    public const int Distance = 42;
    public const double LandOffset = 0.3;
    /// <summary>Items after the winner, so the reel never shows an empty end.</summary>
    public const int Trailing = 4;

    public const string SpinSound = "case_spin";
    public static string RevealSound(CaseRarity r) => "case_reveal_" + CaseOdds.Key(r);

    /// <summary>(time, position) points the reel moves through linearly; flat before the first, at the last after it.</summary>
    public static readonly IReadOnlyList<(double T, double Pos)> Knots = BuildKnots();

    private static IReadOnlyList<(double, double)> BuildKnots()
    {
        var k = new List<(double, double)> { (0, 0), (Lead - (Ticks[1] - Ticks[0]), 0) };
        for (int i = 0; i < Ticks.Count; i++) k.Add((Lead + Ticks[i], i + 0.5));
        k.Add((SpinSeconds, Distance + LandOffset));
        return k;
    }

    public static double Position(double t)
    {
        if (t <= 0) return 0;
        for (int i = 1; i < Knots.Count; i++)
        {
            var (t1, p1) = Knots[i];
            if (t > t1) continue;
            var (t0, p0) = Knots[i - 1];
            return t1 <= t0 ? p1 : p0 + (p1 - p0) * (t - t0) / (t1 - t0);
        }
        return Distance + LandOffset;
    }

    /// <summary>The item under the marker at time t (0 at the start, <see cref="Distance"/> at the end).</summary>
    public static int Centered(double t) => Math.Min(Distance, (int)Math.Floor(Position(t) + 0.5 + 1e-9));

    /// <summary>A reel of <see cref="Distance"/> + 1 + <see cref="Trailing"/> items with <paramref name="winner"/> at index <see cref="Distance"/>; the rest rolled with the real odds.</summary>
    public static List<T> Build<T>(Random rng, T winner, Func<CaseRarity, T> item)
    {
        var reel = new List<T>(Distance + 1 + Trailing);
        for (int i = 0; i <= Distance + Trailing; i++) reel.Add(i == Distance ? winner : item(CaseOdds.Roll(rng)));
        return reel;
    }
}

/// <summary>One reel item as the overlay shows it.</summary>
public sealed record CaseItem(string Label, CaseRarity Rarity);

/// <summary>A case on the stream overlay: the reel (winner at <see cref="CaseReel.Distance"/>) and the result text.</summary>
public sealed record CaseView(string Id, string Title, IReadOnlyList<CaseItem> Items, CaseRarity WinnerRarity, string Result);

/// <summary>
/// Shows a case opening on the overlay. <see cref="Show"/> starts its spin now; <see cref="Clear"/> removes it (paused).
/// <see cref="Pin"/> keeps the landed result up with a note (Mystery Buy waiting for the round start) until
/// <see cref="Unpin"/>, which shows a last note briefly before the case goes away.
/// </summary>
public interface ICaseHud
{
    void Show(CaseView view);
    void Clear(string id);
    void Pin(string id, string note);
    void Unpin(string id, string note);
}

public sealed class NoCaseHud : ICaseHud
{
    public static readonly NoCaseHud Instance = new();
    public void Show(CaseView view) { }
    public void Clear(string id) { }
    public void Pin(string id, string note) { }
    public void Unpin(string id, string note) { }
}

/// <summary>
/// Per-activation spin state, driven by dt. <see cref="Begin"/> (re)starts at t = 0 unless already landed;
/// <see cref="Advance"/> reports each item that comes under the marker and the landing.
/// </summary>
public sealed class CaseSpin
{
    private double _t;
    private int _centered;

    public bool Spinning { get; private set; }
    public bool Landed { get; private set; }

    public void Reset() { _t = 0; _centered = 0; Spinning = false; Landed = false; }

    /// <summary>Starts (or restarts, after a pause) the spin from the first item. No-op once landed.</summary>
    public void Begin()
    {
        if (Landed) return;
        _t = 0;
        _centered = 0;
        Spinning = true;
    }

    /// <summary>A pause cuts the spin; <see cref="Begin"/> restarts it.</summary>
    public void Interrupt() => Spinning = false;

    /// <summary>Indices that came under the marker during this step (in order) and whether the winner just landed.</summary>
    public (IReadOnlyList<int> Passed, bool LandedNow) Advance(TimeSpan dt)
    {
        if (!Spinning) return (Array.Empty<int>(), false);
        _t += dt.TotalSeconds;
        var now = CaseReel.Centered(_t);
        List<int>? passed = null;
        while (_centered < now) (passed ??= new()).Add(++_centered);
        bool landed = _t >= CaseReel.SpinSeconds;
        if (landed) { Spinning = false; Landed = true; }
        return (passed ?? (IReadOnlyList<int>)Array.Empty<int>(), landed);
    }
}
