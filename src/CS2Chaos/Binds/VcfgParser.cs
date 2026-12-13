namespace CS2Chaos.Binds;

public static class VcfgParser
{
    /// <summary>Key name -> command string, from the config/bindings block only (file order preserved).</summary>
    public static IReadOnlyDictionary<string, string> ParseBindings(string text)
    {
        var root = KeyValues.Parse(text);
        var config = root.Children.FirstOrDefault(n => n.Key.Equals("config", StringComparison.OrdinalIgnoreCase) && n.Value is null)
            ?? throw new FormatException("No 'config' block found.");
        var bindings = config.Children.FirstOrDefault(n => n.Key.Equals("bindings", StringComparison.OrdinalIgnoreCase) && n.Value is null)
            ?? throw new FormatException("No 'bindings' block found.");

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in bindings.Children)
            if (n.Value is not null) result[n.Key] = n.Value;
        return result;
    }
}
