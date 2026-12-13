namespace CS2Chaos.Core;

/// <summary>The app's visual themes. The panel styles itself from the id; the tray menu picks matching colors.</summary>
public static class Themes
{
    public const string Default = "chaos";
    public const string Cs2 = "cs2";

    /// <summary>Id and display name, in menu order.</summary>
    public static readonly IReadOnlyList<(string Id, string Name)> All = new[]
    {
        (Default, "Chaos"),
        (Cs2, "CS2 menu"),
    };

    /// <summary>A known theme id, or the default for anything else (null, typos, themes from a newer version).</summary>
    public static string Normalize(string? id)
    {
        var t = (id ?? "").Trim().ToLowerInvariant();
        foreach (var (known, _) in All)
            if (t == known) return known;
        return Default;
    }
}
