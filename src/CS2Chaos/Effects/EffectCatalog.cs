namespace CS2Chaos.Effects;

public sealed class EffectCatalog
{
    private readonly Dictionary<string, IEffect> _byId;

    public EffectCatalog(IEnumerable<IEffect> all)
    {
        All = all.ToList();
        _byId = new Dictionary<string, IEffect>(StringComparer.Ordinal);
        foreach (var e in All) _byId[e.Id] = e;
    }

    public IReadOnlyList<IEffect> All { get; }

    public IEffect? Get(string id) => _byId.GetValueOrDefault(id);
}
