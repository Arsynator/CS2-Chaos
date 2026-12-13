using CS2Chaos.Binds;

namespace CS2Chaos.Console;

/// <summary>
/// Cvar values from CS2's convars vcfg files (<c>config/convars</c>). Files are re-read when their write time or
/// length changes (checked on each access). On duplicates the earlier file wins: pass the USER file first, then the
/// machine file. Missing or unparsable files are ignored.
/// </summary>
public sealed class CvarSnapshot
{
    private readonly Func<IEnumerable<string>> _files;
    private readonly object _lock = new();
    private string _stamp = "";
    private Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

    public CvarSnapshot(Func<IEnumerable<string>> files) => _files = files;

    /// <summary>
    /// CS2 defaults for cvars that the vcfg omits while they are at their default. Used only when the FIRST (user)
    /// file's <c>config/convars</c> block was parsed: a machine file alone says nothing about the user's own settings
    /// (a left-hander whose user file failed to parse must not get "false" journaled). Mouse cvars (sensitivity, m_yaw, m_pitch) are deliberately absent:
    /// a wrong guess there would leave the streamer's aim changed.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Fallbacks { get; } =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["crosshair"] = "1",
            ["cl_draw_only_deathnotices"] = "0",
            ["cl_prefer_lefthanded"] = "false", // CS2 default; a left-handed streamer's vcfg holds the non-default value
            // No "cl_crosshaircolor": CS2 configs that colour the crosshair through r/g/b don't save it, and guessing "1"
            // turned a streamer's white crosshair green on restore. Without a saved value it is never changed.
            ["cl_crosshaircolor_r"] = "50",
            ["cl_crosshaircolor_g"] = "250",
            ["cl_crosshaircolor_b"] = "50",
        };

    private bool _userParsed;

    public string? Get(string name)
    {
        lock (_lock)
        {
            Refresh();
            if (_values.TryGetValue(name, out var v)) return v;
            return _userParsed && Fallbacks.TryGetValue(name, out var f) ? f : null;
        }
    }

    private void Refresh()
    {
        var files = _files().ToList();
        var stamp = string.Join("|", files.Select(Stamp));
        if (stamp == _stamp) return;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool userParsed = false;
        for (int i = 0; i < files.Count; i++)
        {
            var f = files[i];
            try
            {
                if (!System.IO.File.Exists(f)) continue;
                var root = KeyValues.Parse(System.IO.File.ReadAllText(f));
                var config = root.Children.FirstOrDefault(n => n.Value is null && n.Key.Equals("config", StringComparison.OrdinalIgnoreCase));
                var convars = config?.Children.FirstOrDefault(n => n.Value is null && n.Key.Equals("convars", StringComparison.OrdinalIgnoreCase));
                if (convars is null) continue;
                if (i == 0) userParsed = true;
                foreach (var n in convars.Children)
                    if (n.Value is not null) values.TryAdd(n.Key, n.Value);
            }
            catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException) { }
        }
        _values = values;
        _userParsed = userParsed;
        _stamp = stamp;
    }

    private static string Stamp(string f)
    {
        try
        {
            var fi = new FileInfo(f);
            return fi.Exists ? $"{f}:{fi.LastWriteTimeUtc.Ticks}:{fi.Length}" : $"{f}:-";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return $"{f}:?"; }
    }
}
