namespace CS2Chaos.Effects;

/// <summary>
/// Simon Says: <see cref="Length"/> arrows flash one by one, then the streamer repeats them with the arrow keys or WASD.
/// A wrong arrow fails. The view's <c>Prompt</c> is the sequence ("ULRD"), <c>Count</c> the arrow being shown (-1 once
/// it's the streamer's turn) and <c>Typed</c> what has been entered.
/// </summary>
public sealed class QteSimonEffect : QteEffect
{
    public const int Length = 5;
    public const double ShowSeconds = 0.75, InputSeconds = 6.0;
    private string _seq = "", _typed = "";
    private double _shown, _left;

    public QteSimonEffect() : base("qte_simon", "Simon Says") { }

    protected override double MaxSeconds => Length * ShowSeconds + InputSeconds;
    protected override string Kind => "simon";

    protected override void Setup(EffectContext ctx)
    {
        var c = new char[Length];
        for (int i = 0; i < Length; i++) c[i] = "ULRD"[ctx.Rng.Next(4)];
        _seq = new string(c);
    }

    protected override void Restart() { _shown = 0; _left = InputSeconds; _typed = ""; }

    private bool Showing => _shown < Length * ShowSeconds;

    /// <summary>U/L/R/D for the arrow keys and WASD, else null.</summary>
    public static char? ArrowOf(int vk) => vk switch
    {
        0x26 or 0x57 => 'U',
        0x25 or 0x41 => 'L',
        0x27 or 0x44 => 'R',
        0x28 or 0x53 => 'D',
        _ => null,
    };

    protected override void OnKey(int vk)
    {
        if (Showing || ArrowOf(vk) is not { } a) return; // keys while it is still showing don't count
        if (a != _seq[_typed.Length]) { Fail(); return; }
        _typed += a;
        if (_typed.Length == Length) Pass();
    }

    protected override bool Advance(double seconds)
    {
        if (Showing) { _shown += seconds; return false; }
        return (_left -= seconds) <= 0;
    }

    protected override QteView View(string state)
    {
        int showing = Showing ? (int)(_shown / ShowSeconds) : -1;
        // While showing, a short gap between arrows so the same arrow twice reads as two flashes.
        bool gap = Showing && _shown % ShowSeconds > ShowSeconds * 0.8;
        return new(Id, Kind, "SIMON SAYS", Showing ? "watch" : "your turn", _seq, _typed, gap ? -2 : showing, Length,
            Showing ? InputSeconds : Math.Max(0, _left), InputSeconds, state);
    }
}

/// <summary>Quick Maths: <see cref="Problems"/> sums in <see cref="Seconds"/>. Type the answer (it checks itself); a wrong one deals a new sum.</summary>
public sealed class QteMathsEffect : QteEffect
{
    public const int Problems = 3;
    public const double Seconds = 15;
    private int _a, _b, _answer, _done;
    private char _op;
    private string _typed = "";
    private double _left;
    private Random _rng = new();

    public QteMathsEffect() : base("qte_maths", "Quick Maths") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "maths";

    protected override void Setup(EffectContext ctx) => _rng = new Random(ctx.Rng.Next());

    protected override void Restart() { _left = Seconds; _done = 0; _typed = ""; Deal(); }

    private void Deal()
    {
        switch (_rng.Next(3))
        {
            case 0: _a = _rng.Next(12, 60); _b = _rng.Next(8, 40); _op = '+'; _answer = _a + _b; break;
            case 1: _a = _rng.Next(30, 90); _b = _rng.Next(5, _a - 5); _op = '-'; _answer = _a - _b; break;
            default: _a = _rng.Next(3, 10); _b = _rng.Next(3, 10); _op = '×'; _answer = _a * _b; break;
        }
        _typed = "";
    }

    protected override void OnKey(int vk)
    {
        if (vk == VkBack) { if (_typed.Length > 0) _typed = _typed[..^1]; return; }
        if (CharOf(vk) is not { } c || !char.IsDigit(c)) return;
        _typed += c;
        var want = _answer.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (_typed.Length < want.Length) return;
        if (_typed == want)
        {
            if (++_done >= Problems) { Pass(); return; }
        }
        Deal(); // right: the next one; wrong: a new one (the clock keeps going)
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "QUICK MATHS", "", $"{_a} {_op} {_b} =", _typed,
        _done, Problems, Math.Max(0, _left), Seconds, state);
}

/// <summary>
/// Accept the Terms: a long licence agreement. S (or the down arrow) scrolls a page; at the bottom, Y accepts. Y before
/// the end only nags. <c>Count</c> is the page, <c>Target</c> the number of pages.
/// </summary>
public sealed class QteTermsEffect : QteEffect
{
    public const int Pages = 8;
    public const double Seconds = 12;
    private int _page;
    private bool _nag;
    private double _left;

    public QteTermsEffect() : base("qte_terms", "Accept the Terms") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "terms";

    protected override void Setup(EffectContext ctx) { }

    protected override void Restart() { _left = Seconds; _page = 0; _nag = false; }

    protected override void OnKey(int vk)
    {
        if (vk is 0x53 or 0x28 or 0x22) { if (_page < Pages - 1) _page++; _nag = false; return; } // S, down, page down
        if (vk == 0x59) // Y
        {
            if (_page >= Pages - 1) Pass();
            else _nag = true;
        }
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "End User License Agreement",
        _nag ? "Please read the whole agreement first." : "", "", "", _page, Pages, Math.Max(0, _left), Seconds, state);
}

/// <summary>
/// Typing Test: type a short sentence. A wrong key doesn't move on and counts as a mistake; <see cref="MaxMistakes"/>
/// fails. <c>Prompt</c> is the sentence, <c>Typed</c> what is right so far, <c>Count</c> the mistakes.
/// </summary>
public sealed class QteTypingEffect : QteEffect
{
    public const int MaxMistakes = 3;
    public const double Seconds = 14;
    public static readonly string[] Sentences =
    {
        "i love the awp", "rush b no stop", "eco round again", "nice smoke bro", "who flashed me",
        "one tap machine", "save your gun", "plant the bomb", "drop me a deagle", "check the corners",
    };
    private string _text = "", _typed = "";
    private int _mistakes;
    private double _left;

    public QteTypingEffect() : base("qte_typing", "Typing Test") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "typing";

    protected override void Setup(EffectContext ctx) => _text = Sentences[ctx.Rng.Next(Sentences.Length)];

    protected override void Restart() { _left = Seconds; _typed = ""; _mistakes = 0; }

    protected override void OnKey(int vk)
    {
        char? c = vk == 0x20 ? ' ' : CharOf(vk) is { } k ? char.ToLowerInvariant(k) : null;
        if (c is null) return;
        if (c == _text[_typed.Length])
        {
            _typed += c;
            if (_typed.Length == _text.Length) Pass();
            return;
        }
        if (++_mistakes >= MaxMistakes) Fail();
    }

    protected override bool Advance(double seconds) => (_left -= seconds) <= 0;

    protected override QteView View(string state) => new(Id, Kind, "TYPING TEST", "", _text, _typed, _mistakes,
        MaxMistakes, Math.Max(0, _left), Seconds, state);
}

/// <summary>
/// Rhythm Bar: a marker sweeps across a bar; press Space while it is in the green zone, <see cref="Hits"/> times. A press
/// outside the zone fails. Each hit moves the zone. <c>Prompt</c> is the zone ("start,width" in percent), <c>Typed</c> the
/// marker position in percent, <c>Count</c> the hits.
/// </summary>
public sealed class QteRhythmEffect : QteEffect
{
    public const int Hits = 3;
    public const double Seconds = 10, SweepSeconds = 1.4, ZoneWidth = 0.18;
    private double _t, _left, _zone;
    private int _hits;
    private Random _rng = new();

    public QteRhythmEffect() : base("qte_rhythm", "Rhythm Bar") { }

    protected override double MaxSeconds => Seconds;
    protected override string Kind => "rhythm";

    protected override void Setup(EffectContext ctx) => _rng = new Random(ctx.Rng.Next());

    protected override void Restart() { _t = 0; _left = Seconds; _hits = 0; MoveZone(); }

    private void MoveZone() => _zone = 0.1 + _rng.NextDouble() * (0.8 - ZoneWidth);

    /// <summary>Marker position 0..1: back and forth, one way per <see cref="SweepSeconds"/>.</summary>
    public static double MarkerAt(double t)
    {
        var p = t / SweepSeconds % 2;
        return p <= 1 ? p : 2 - p;
    }

    /// <summary>The zone's start (0..1), for tests.</summary>
    public double Zone => _zone;
    /// <summary>The marker now (0..1), for tests.</summary>
    public double Marker => MarkerAt(_t);

    protected override void OnKey(int vk)
    {
        if (vk != 0x20) return; // Space
        var m = MarkerAt(_t);
        if (m < _zone - 0.02 || m > _zone + ZoneWidth + 0.02) { Fail(); return; } // a little slack for the picture's lag
        if (++_hits >= Hits) { Pass(); return; }
        MoveZone();
    }

    protected override bool Advance(double seconds)
    {
        _t += seconds;
        return (_left -= seconds) <= 0;
    }

    private static string P(double v) => ((int)Math.Round(v * 100)).ToString(System.Globalization.CultureInfo.InvariantCulture);

    protected override QteView View(string state) => new(Id, Kind, "HIT THE GREEN", "", $"{P(_zone)},{P(ZoneWidth)}",
        P(MarkerAt(_t)), _hits, Hits, Math.Max(0, _left), Seconds, state);
}
