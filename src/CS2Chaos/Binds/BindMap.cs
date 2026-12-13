namespace CS2Chaos.Binds;

public sealed class BindMap
{
    private static readonly IReadOnlyList<InputKey> NoKeys = Array.Empty<InputKey>();

    private readonly Dictionary<string, List<InputKey>> _keys;
    private readonly Dictionary<string, IReadOnlyList<string>> _names;
    private readonly Dictionary<string, string> _raw;

    public static BindMap Empty { get; } = new(new Dictionary<string, List<InputKey>>(), new Dictionary<string, IReadOnlyList<string>>(),
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

    private BindMap(Dictionary<string, List<InputKey>> keys, Dictionary<string, IReadOnlyList<string>> names, Dictionary<string, string> raw)
    {
        _keys = keys;
        _names = names;
        _raw = raw;
    }

    public static BindMap FromBindings(IReadOnlyDictionary<string, string> bindings)
    {
        var keys = new Dictionary<string, List<InputKey>>(StringComparer.OrdinalIgnoreCase);
        var names = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (keyName, value) in bindings)
        {
            var key = KeyNames.FromCs2(keyName);
            if (key is null) continue;
            foreach (var part in value.Split(';'))
            {
                var trimmed = part.Trim();
                if (trimmed.Length == 0) continue;
                var action = trimmed.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0];
                if (action.Equals("<unbound>", StringComparison.OrdinalIgnoreCase)) continue;
                if (!keys.TryGetValue(action, out var kl)) keys[action] = kl = new();
                if (!kl.Contains(key.Value)) kl.Add(key.Value);
                if (!names.TryGetValue(action, out var nl)) names[action] = nl = new();
                if (!nl.Contains(keyName, StringComparer.OrdinalIgnoreCase)) nl.Add(keyName);
            }
        }

        var raw = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (keyName, value) in bindings) raw[keyName] = value;

        return new BindMap(keys, names.ToDictionary(p => p.Key, p => (IReadOnlyList<string>)p.Value, StringComparer.OrdinalIgnoreCase), raw);
    }

    public IReadOnlyList<InputKey> KeysFor(string action) =>
        _keys.TryGetValue(action, out var l) ? l : NoKeys;

    public InputKey? FirstKeyFor(string action) =>
        _keys.TryGetValue(action, out var l) && l.Count > 0 ? l[0] : null;

    public bool IsBound(string action) => _keys.ContainsKey(action);

    public IReadOnlyDictionary<string, IReadOnlyList<string>> KeyNamesByAction => _names;

    /// <summary>Key name -> raw bind value exactly as in the vcfg (including "&lt;unbound&gt;"), case-insensitive.</summary>
    public IReadOnlyDictionary<string, string> RawBindings => _raw;
}
