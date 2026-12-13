using System.Text.Json;

namespace CS2Chaos.Console;

/// <summary>What one owner changed, and how to undo it.</summary>
public sealed class JournalEntry
{
    /// <summary>Generic restore commands from <see cref="IGameConsole.Apply"/>, in journaling order.</summary>
    public List<string> RestoreCommands { get; set; } = new();
    /// <summary>
    /// Restore commands journaled by a release-only apply (apply == restore, e.g. "-attack" after a rebind): they hold
    /// nothing, so they never count as a takeover of the same command. Missing in older journals = none.
    /// </summary>
    public List<string>? ReleaseOnly { get; set; } = new();
    /// <summary>Cvar name -> value before the first change by this owner.</summary>
    public Dictionary<string, string> CvarOriginals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Key name -> raw bind before the first change by this owner (null = unbound).</summary>
    public Dictionary<string, string?> BindOriginals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Cvar name -> every value this owner set.</summary>
    public Dictionary<string, HashSet<string>> AppliedCvars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Key name -> every raw bind this owner set (unbind recorded as <c>&lt;unbound&gt;</c>).</summary>
    public Dictionary<string, HashSet<string>> AppliedBinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The owner was restored; this entry stays until its restore commands were sent three times.</summary>
    public bool Restoring { get; set; }

    internal JournalEntry Clone() => new()
    {
        RestoreCommands = new List<string>(RestoreCommands),
        ReleaseOnly = new List<string>(ReleaseOnly ?? new()),
        CvarOriginals = new Dictionary<string, string>(CvarOriginals ?? new(), StringComparer.OrdinalIgnoreCase),
        BindOriginals = new Dictionary<string, string?>(BindOriginals ?? new(), StringComparer.OrdinalIgnoreCase),
        AppliedCvars = CopySets(AppliedCvars),
        AppliedBinds = CopySets(AppliedBinds),
        Restoring = Restoring,
    };

    internal static Dictionary<string, HashSet<string>> CopySets(Dictionary<string, HashSet<string>>? d)
    {
        var r = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        if (d is null) return r;
        foreach (var (k, v) in d)
        {
            if (v is null) continue;
            if (!r.TryGetValue(k, out var set)) r[k] = set = new HashSet<string>(StringComparer.Ordinal);
            set.UnionWith(v);
        }
        return r;
    }
}

/// <summary>
/// True originals of finished restores. CS2 may still hold an effect's value in its vcfg after the restore was sent
/// (e.g. it saved while the effect was active), so these win over the vcfg until the vcfg shows the same value again.
/// </summary>
public sealed class JournalBaseline
{
    public Dictionary<string, string> Cvars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Key name -> raw bind (null = unbound).</summary>
    public Dictionary<string, string?> Binds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Values the app's effects set per cvar: a vcfg showing one of these is the effect's leftover, not the streamer's choice.</summary>
    public Dictionary<string, HashSet<string>> AppliedCvars { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Raw binds the app's effects set per key (unbind = <c>&lt;unbound&gt;</c>).</summary>
    public Dictionary<string, HashSet<string>> AppliedBinds { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Persisted record of every bind/cvar/command the app changed in CS2, keyed by owner, plus the baseline of true
/// originals. Every change is written to disk (temp file + move) before the caller sends it; if the save fails the
/// in-memory change is rolled back. A journal that exists but cannot be read fails closed: <see cref="LoadError"/>
/// is set and every save returns false, so nothing is applied and the file is never overwritten. A corrupt file, or
/// one without an <c>Entries</c> property (older layout), is moved aside to <c>.bad-yyyyMMdd-HHmmss</c>. Thread-safe.
/// </summary>
public sealed class RestoreJournal
{
    private const string RestoringMarker = "#restoring#";
    private const int LoadAttempts = 3;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private sealed class JournalFile
    {
        public Dictionary<string, JournalEntry>? Entries { get; set; }
        public JournalBaseline? Baseline { get; set; }
    }

    private readonly string _path;
    private readonly object _lock = new();
    private readonly Dictionary<string, JournalEntry> _entries = new();
    private readonly JournalBaseline _baseline = new();

    /// <param name="retryDelayMs">Pause between read attempts of an unreadable file (3 attempts).</param>
    public RestoreJournal(string path, int retryDelayMs = 100)
    {
        _path = path;
        Load(retryDelayMs);
    }

    /// <summary>Set when the journal file exists but could not be read: the journal is read-only (fails closed).</summary>
    public string? LoadError { get; private set; }

    /// <summary>All journal keys: active owners and restoring entries.</summary>
    public IReadOnlyList<string> Keys { get { lock (_lock) return _entries.Keys.ToList(); } }

    /// <summary>Keys of owners whose changes are still active (not yet restored).</summary>
    public IReadOnlyList<string> ActiveOwners { get { lock (_lock) return _entries.Where(p => !p.Value.Restoring).Select(p => p.Key).ToList(); } }

    /// <summary>A copy of the entry, or null.</summary>
    public JournalEntry? Get(string key) { lock (_lock) return _entries.TryGetValue(key, out var e) ? e.Clone() : null; }

    /// <summary>A copy of the baseline.</summary>
    public JournalBaseline Baseline
    {
        get
        {
            lock (_lock) return new JournalBaseline
            {
                Cvars = new(_baseline.Cvars, StringComparer.OrdinalIgnoreCase),
                Binds = new(_baseline.Binds, StringComparer.OrdinalIgnoreCase),
                AppliedCvars = JournalEntry.CopySets(_baseline.AppliedCvars),
                AppliedBinds = JournalEntry.CopySets(_baseline.AppliedBinds),
            };
        }
    }

    /// <summary>
    /// Adds a generic restore command (deduplicated). False if it could not be saved (then nothing changed).
    /// <paramref name="releaseOnly"/>: the apply was the release itself (holds nothing, see <see cref="JournalEntry.ReleaseOnly"/>).
    /// The same owner journaling the command once as a real hold makes it a hold.
    /// </summary>
    public bool AddRestore(string owner, string command, bool releaseOnly = false)
    {
        lock (_lock)
        {
            bool created = !_entries.TryGetValue(owner, out var e);
            e ??= _entries[owner] = new JournalEntry();
            e.ReleaseOnly ??= new();
            bool known = e.RestoreCommands.Contains(command);
            bool wasReleaseOnly = e.ReleaseOnly.Contains(command);
            if (known && (releaseOnly || !wasReleaseOnly)) return true; // nothing changes
            if (!known) e.RestoreCommands.Add(command);
            if (releaseOnly) e.ReleaseOnly.Add(command); else e.ReleaseOnly.Remove(command);
            if (Save()) return true;
            if (!known) e.RestoreCommands.Remove(command);
            if (releaseOnly) e.ReleaseOnly.Remove(command); else if (wasReleaseOnly) e.ReleaseOnly.Add(command);
            if (created) _entries.Remove(owner);
            return false;
        }
    }

    /// <summary>
    /// Records cvar originals not yet journaled for this owner, and the values it applies.
    /// False if they could not be saved (then nothing changed).
    /// </summary>
    public bool AddCvarOriginals(string owner, IEnumerable<KeyValuePair<string, string>> originals,
        IEnumerable<KeyValuePair<string, string>>? applied = null) =>
        AddOriginals(owner, originals, applied ?? Array.Empty<KeyValuePair<string, string>>(), e => e.CvarOriginals, e => e.AppliedCvars);

    /// <summary>
    /// Records bind originals not yet journaled for this owner, and the raw binds it applies (null = unbind).
    /// False if they could not be saved (then nothing changed).
    /// </summary>
    public bool AddBindOriginals(string owner, IEnumerable<KeyValuePair<string, string?>> originals,
        IEnumerable<KeyValuePair<string, string?>>? applied = null) =>
        AddOriginals(owner, originals,
            (applied ?? Array.Empty<KeyValuePair<string, string?>>()).Select(p => new KeyValuePair<string, string>(p.Key, NormBind(p.Value))),
            e => e.BindOriginals, e => e.AppliedBinds);

    private bool AddOriginals<T>(string owner, IEnumerable<KeyValuePair<string, T>> originals, IEnumerable<KeyValuePair<string, string>> applied,
        Func<JournalEntry, Dictionary<string, T>> pick, Func<JournalEntry, Dictionary<string, HashSet<string>>> pickApplied)
    {
        lock (_lock)
        {
            bool created = !_entries.TryGetValue(owner, out var e);
            e ??= _entries[owner] = new JournalEntry();
            var dict = pick(e);
            var appliedDict = pickApplied(e);
            var added = new List<string>();
            var addedApplied = new List<(string Name, string Value, bool NewSet)>();
            foreach (var (name, value) in originals)
                if (dict.TryAdd(name, value)) added.Add(name);
            foreach (var (name, value) in applied)
            {
                bool newSet = !appliedDict.TryGetValue(name, out var set);
                if (newSet) appliedDict[name] = set = new HashSet<string>(StringComparer.Ordinal);
                if (set!.Add(value)) addedApplied.Add((name, value, newSet));
            }
            if (added.Count == 0 && addedApplied.Count == 0)
            {
                if (created) _entries.Remove(owner);
                return true;
            }
            if (Save()) return true;
            foreach (var name in added) dict.Remove(name);
            foreach (var (name, value, newSet) in addedApplied)
                if (newSet) appliedDict.Remove(name); else appliedDict[name].Remove(value);
            if (created) _entries.Remove(owner);
            return false;
        }
    }

    /// <summary>Unbound in any spelling (null or "&lt;unbound&gt;") as one value.</summary>
    private static string NormBind(string? raw) =>
        raw is null || raw.Equals("<unbound>", StringComparison.OrdinalIgnoreCase) ? "<unbound>" : raw;

    /// <summary>
    /// Marks the owner's entry as restoring under a new unique key (so the owner can start fresh at once) and
    /// returns that key, or null if the owner has no entry. If the save fails the file still holds the active entry,
    /// which a later start replays: harmless.
    /// </summary>
    public string? Retire(string owner)
    {
        lock (_lock)
        {
            if (!_entries.TryGetValue(owner, out var e) || e.Restoring) return null;
            _entries.Remove(owner);
            var key = owner + RestoringMarker + Guid.NewGuid().ToString("N")[..8];
            e.Restoring = true;
            _entries[key] = e;
            Save();
            return key;
        }
    }

    /// <summary>
    /// Forgets the baseline original of <paramref name="name"/> (e.g. a value that was only ever a guess). Active and
    /// restoring entries are left alone. True if something was removed and saved.
    /// </summary>
    public bool ForgetBaselineCvar(string name)
    {
        lock (_lock)
        {
            if (LoadError is not null || !_baseline.Cvars.ContainsKey(name)) return false;
            var old = _baseline.Cvars[name];
            var applied = _baseline.AppliedCvars.TryGetValue(name, out var a) ? a : null;
            _baseline.Cvars.Remove(name);
            _baseline.AppliedCvars.Remove(name);
            if (Save()) return true;
            _baseline.Cvars[name] = old;
            if (applied is not null) _baseline.AppliedCvars[name] = applied;
            return false;
        }
    }

    /// <summary>
    /// Drops a finished entry, moving its originals into the baseline (an existing baseline value is older, so it
    /// wins) and merging its applied values into the baseline's.
    /// </summary>
    public void Finish(string key)
    {
        lock (_lock)
        {
            if (!_entries.Remove(key, out var e)) return;
            foreach (var (name, value) in e.CvarOriginals) _baseline.Cvars.TryAdd(name, value);
            foreach (var (name, value) in e.BindOriginals) _baseline.Binds.TryAdd(name, value);
            MergeSets(_baseline.AppliedCvars, e.AppliedCvars);
            MergeSets(_baseline.AppliedBinds, e.AppliedBinds);
            Save();
        }
    }

    private static void MergeSets(Dictionary<string, HashSet<string>> into, Dictionary<string, HashSet<string>> from)
    {
        foreach (var (name, values) in from)
        {
            if (!into.TryGetValue(name, out var set)) into[name] = set = new HashSet<string>(StringComparer.Ordinal);
            set.UnionWith(values);
        }
    }

    /// <summary>The journaled original of a cvar: any entry (active or restoring), else the baseline.</summary>
    /// <param name="current">
    /// The value CS2's vcfg shows now. The baseline is used only while the vcfg is silent (null) or shows a value an
    /// effect applied; any other value is the streamer's choice, so the baseline entry is dropped and false returned.
    /// </param>
    public bool TryCvarOriginal(string name, string? current, out string value)
    {
        lock (_lock)
        {
            foreach (var e in _entries.Values)
                if (e.CvarOriginals.TryGetValue(name, out var v)) { value = v; return true; }
            if (_baseline.Cvars.TryGetValue(name, out var b))
            {
                bool leftover = current is null
                    || (!string.Equals(b, current, StringComparison.Ordinal)
                        && _baseline.AppliedCvars.TryGetValue(name, out var applied) && applied.Contains(current));
                if (leftover) { value = b; return true; }
                // The vcfg matches the original again, or the streamer chose a new value.
                _baseline.Cvars.Remove(name);
                _baseline.AppliedCvars.Remove(name);
                Save();
            }
            value = "";
            return false;
        }
    }

    /// <summary>The journaled original of a bind: any entry (active or restoring), else the baseline. Null value = unbound.</summary>
    /// <param name="current">
    /// The raw bind CS2's vcfg shows now (null or "&lt;unbound&gt;" = unbound). The baseline is used only while the
    /// vcfg shows a bind an effect applied; any other value drops the baseline entry and false is returned.
    /// </param>
    public bool TryBindOriginal(string keyName, string? current, out string? value)
    {
        lock (_lock)
        {
            foreach (var e in _entries.Values)
                if (e.BindOriginals.TryGetValue(keyName, out var v)) { value = v; return true; }
            if (_baseline.Binds.TryGetValue(keyName, out var b))
            {
                var cur = NormBind(current);
                bool leftover = cur != NormBind(b)
                    && _baseline.AppliedBinds.TryGetValue(keyName, out var applied) && applied.Contains(cur);
                if (leftover) { value = b; return true; }
                _baseline.Binds.Remove(keyName);
                _baseline.AppliedBinds.Remove(keyName);
                Save();
            }
            value = null;
            return false;
        }
    }

    /// <summary>True if an active (not restoring) owner has journaled this cvar.</summary>
    public bool CvarHeldByActiveOwner(string name)
    {
        lock (_lock) return _entries.Values.Any(e => !e.Restoring && e.CvarOriginals.ContainsKey(name));
    }

    /// <summary>True if an active (not restoring) owner has journaled this key.</summary>
    public bool BindHeldByActiveOwner(string keyName)
    {
        lock (_lock) return _entries.Values.Any(e => !e.Restoring && e.BindOriginals.ContainsKey(keyName));
    }

    /// <summary>
    /// True if an active (not restoring) owner has journaled exactly this generic restore command, i.e. the change it
    /// undoes (e.g. "+forward" for "-forward") was applied again and is live: sending it now would cancel that.
    /// Release-only commands (<see cref="JournalEntry.ReleaseOnly"/>) hold nothing and never count.
    /// </summary>
    public bool RestoreHeldByActiveOwner(string command)
    {
        lock (_lock)
            return _entries.Values.Any(e => !e.Restoring && e.RestoreCommands.Contains(command, StringComparer.Ordinal)
                && !(e.ReleaseOnly?.Contains(command, StringComparer.Ordinal) ?? false));
    }

    private bool Save()
    {
        if (LoadError is not null) return false; // never overwrite a journal we could not read
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new JournalFile { Entries = _entries, Baseline = _baseline }, Json));
            File.Move(tmp, _path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    private void Load(int retryDelayMs)
    {
        string? text = null;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (!File.Exists(_path)) return;
                text = File.ReadAllText(_path);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt >= LoadAttempts)
                {
                    LoadError = $"Restore journal could not be read ({ex.Message}); bind/cvar effects are disabled until restart.";
                    return;
                }
                Thread.Sleep(retryDelayMs);
            }
        }

        if (string.IsNullOrWhiteSpace(text)) return;

        JournalFile? file;
        try { file = JsonSerializer.Deserialize<JournalFile>(text, Json); }
        catch (JsonException) { file = null; }
        if (file?.Entries is null)
        {
            // Corrupt, or a format without "Entries" (e.g. the first Task 13 layout): keep it for a human, never overwrite.
            MoveAside();
            return;
        }

        // System.Text.Json builds case-sensitive dictionaries: rebuild them case-insensitive.
        foreach (var (key, e) in file.Entries)
            if (e is not null) _entries[key] = new JournalEntry
            {
                RestoreCommands = e.RestoreCommands ?? new(),
                ReleaseOnly = e.ReleaseOnly ?? new(), // missing (older journal) = nothing is release-only
                CvarOriginals = IgnoreCase(e.CvarOriginals),
                BindOriginals = IgnoreCase(e.BindOriginals),
                AppliedCvars = JournalEntry.CopySets(e.AppliedCvars),
                AppliedBinds = JournalEntry.CopySets(e.AppliedBinds),
                Restoring = e.Restoring,
            };
        foreach (var (k, v) in file.Baseline?.Cvars ?? new()) _baseline.Cvars[k] = v;
        foreach (var (k, v) in file.Baseline?.Binds ?? new()) _baseline.Binds[k] = v;
        MergeSets(_baseline.AppliedCvars, JournalEntry.CopySets(file.Baseline?.AppliedCvars));
        MergeSets(_baseline.AppliedBinds, JournalEntry.CopySets(file.Baseline?.AppliedBinds));
    }

    private void MoveAside()
    {
        var bad = $"{_path}.bad-{DateTime.Now:yyyyMMdd-HHmmss}";
        try { File.Move(_path, bad, overwrite: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadError = $"Restore journal is unreadable and could not be moved aside ({ex.Message}).";
        }
    }

    private static Dictionary<string, T> IgnoreCase<T>(Dictionary<string, T>? d)
    {
        var r = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (d is not null) foreach (var (k, v) in d) r.TryAdd(k, v);
        return r;
    }
}
