namespace CS2Chaos.Voting;

public static class VoteParser
{
    /// <summary>Returns the 1-based option for "N" or "#N" (trimmed), otherwise null.</summary>
    public static int? Parse(string text, int optionCount)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var s = text.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length == 0 || s.Length > 3) return null;
        foreach (var c in s) if (c < '0' || c > '9') return null;
        if (!int.TryParse(s, out var n)) return null;
        return n >= 1 && n <= optionCount ? n : null;
    }
}

public sealed class VoteTally
{
    private readonly int[] _counts;
    private readonly Dictionary<string, int> _byUser = new(StringComparer.OrdinalIgnoreCase);

    public VoteTally(int options) => _counts = new int[options];

    public IReadOnlyList<int> Counts => _counts;
    public int Total => _counts.Sum();

    public void Cast(string user, int option)
    {
        if (option < 1 || option > _counts.Length || string.IsNullOrEmpty(user)) return;
        if (_byUser.TryGetValue(user, out var prev)) _counts[prev - 1]--;
        _byUser[user] = option;
        _counts[option - 1]++;
    }

    /// <summary>1-based winner; ties (and zero votes) are broken randomly.</summary>
    public int PickWinner(Random rng)
    {
        var max = _counts.Length == 0 ? 0 : _counts.Max();
        var tied = new List<int>();
        for (var i = 0; i < _counts.Length; i++)
            if (_counts[i] == max) tied.Add(i + 1);
        return tied[rng.Next(tied.Count)];
    }
}
