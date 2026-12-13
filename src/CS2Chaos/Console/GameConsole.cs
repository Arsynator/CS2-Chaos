using System.Text;
using System.Text.RegularExpressions;
using CS2Chaos.Binds;
using CS2Chaos.Input;

namespace CS2Chaos.Console;

/// <summary>
/// The CS2 console channel. Calls only journal and queue (no sleeping, small journal writes); <see cref="Tick"/>
/// writes the queued lines to cmd.cfg and taps the command key when <c>canSend()</c> and at least
/// <see cref="MinPressGap"/> after the previous press.
/// Restore lines are sent three times: at once, <see cref="ResendDelay"/> after the first send, and on the next
/// <c>canSend()</c> false→true edge or <see cref="ThirdSendDelay"/> after the first send, whichever comes first.
/// Each send leaves out cvars/keys that an active owner has taken over. After the last send the journal entry's
/// originals move to the journal baseline, but only if at least one send went out while GSI said "playing" (or GSI
/// was not connected): otherwise all sends may have hit a menu or the open console, so the entry is kept and sent
/// again on the next transition to playing.
/// </summary>
public sealed partial class GameConsole : IGameConsole
{
    public static readonly TimeSpan MinPressGap = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan ResendDelay = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ThirdSendDelay = TimeSpan.FromSeconds(5);
    public const int TapHoldMs = 60;
    /// <summary>Owner of the setup test's change; its lines (and only its) may be sent before the key is confirmed.</summary>
    public const string SetupTestOwner = "console_test";
    private const int RestoreSends = 3;

    private readonly Func<string?> _cfgDir;
    private readonly Func<InputKey?> _commandKey;
    private readonly Func<bool> _setupConfirmed;
    private readonly IInjector _injector;
    private readonly Func<bool> _canSend;
    private readonly Func<BindMap> _binds;
    private readonly CvarSnapshot _cvars;
    private readonly RestoreJournal _journal;
    private readonly Func<DateTime> _utcNow;
    private readonly Func<GameActivity> _activity;

    private readonly object _lock = new();
    /// <summary>Queued lines; restore lines carry their ticket and target (see <see cref="Ticket"/>).</summary>
    private readonly List<(string Line, Ticket? Ticket, string? Target, bool Test)> _queue = new();
    private readonly Dictionary<string, Ticket> _tickets = new();
    private DateTime _lastPress = DateTime.MinValue;
    private bool _prevCanSend = true;
    private bool _prevTrustworthy = true;

    /// <summary>Restore lines of one retired journal entry. Target: "cvar:name" / "bind:KEY" / "cmd:line" (generic).</summary>
    private sealed class Ticket
    {
        public required string JournalKey { get; init; }
        public required List<(string Line, string? Target)> Lines { get; init; }
        public int Sends { get; set; }
        public bool Queued { get; set; }
        /// <summary>The setup test's restore: may flush before the key is confirmed.</summary>
        public bool Test { get; init; }
        public DateTime FirstSentAt { get; set; }
        public DateTime DueAt { get; set; } = DateTime.MaxValue;
        /// <summary>At least one send went out while CS2 was known to be playing (or GSI was not connected).</summary>
        public bool Trusted { get; set; }
        /// <summary>All sends are done but none is trusted: resent on the next transition to playing.</summary>
        public bool AwaitingPlaying { get; set; }
    }

    /// <summary>
    /// All funcs (<paramref name="commandKey"/>, <paramref name="setupConfirmed"/>, <paramref name="canSend"/>,
    /// <paramref name="binds"/>, <paramref name="utcNow"/>, and the files func of <paramref name="cvars"/>) must be
    /// lock-free and fast: read a volatile field or an immutable snapshot. They are never called while this
    /// instance holds its own lock, but they are called from effect threads that may hold the engine lock.
    /// </summary>
    /// <param name="activity">
    /// GSI's view of the game (default: always <see cref="GameActivity.Unknown"/>). While it is known, a restore is only
    /// finished once one of its sends went out while <see cref="GameActivity.Playing"/>.
    /// </param>
    public GameConsole(string? cfgDir, Func<InputKey?> commandKey, Func<bool> setupConfirmed, IInjector injector,
        Func<bool> canSend, Func<BindMap> binds, CvarSnapshot cvars, RestoreJournal journal, Func<DateTime> utcNow,
        Func<GameActivity>? activity = null)
        : this(() => cfgDir, commandKey, setupConfirmed, injector, canSend, binds, cvars, journal, utcNow, activity) { }

    /// <summary>As above, with a cfg dir that may become known later (the app installs the console setup while running).</summary>
    public GameConsole(Func<string?> cfgDir, Func<InputKey?> commandKey, Func<bool> setupConfirmed, IInjector injector,
        Func<bool> canSend, Func<BindMap> binds, CvarSnapshot cvars, RestoreJournal journal, Func<DateTime> utcNow,
        Func<GameActivity>? activity = null)
    {
        _activity = activity ?? (() => GameActivity.Unknown);
        _cfgDir = cfgDir;
        _commandKey = commandKey;
        _setupConfirmed = setupConfirmed;
        _injector = injector;
        _canSend = canSend;
        _binds = binds;
        _cvars = cvars;
        _journal = journal;
        _utcNow = utcNow;
    }

    /// <summary>Also false while the restore journal failed closed (nothing could be journaled, so nothing may be sent).</summary>
    public bool Ready => ChannelUp && _setupConfirmed();

    /// <summary>
    /// Cfg dir known, command key parsed and the journal readable: the channel can carry lines. Everything but the
    /// setup test (<see cref="SetupTest"/> and its restore) additionally waits for the confirmation (<see cref="Ready"/>),
    /// restores included: an unconfirmed key may not be bound in CS2, and a press into nothing would count as sent.
    /// </summary>
    private bool ChannelUp => _journal.LoadError is null && _cfgDir() is not null && _commandKey() is not null;

    public string? UnavailableReason =>
        _journal.LoadError is not null ? "restore journal unreadable"
        : ChannelUp && _setupConfirmed() ? null
        : "command key not set up";

    /// <summary>
    /// Raised on the <see cref="Tick"/> thread after a flush that wrote generic restore lines (from
    /// <see cref="Apply"/>'s restore, e.g. "-forward"), after the command key tap and outside the lock, with exactly
    /// those lines in send order (first send and every resend). Not raised for cvar/bind restores or plain commands.
    /// A console "-action" releases the action for every key, so the app uses this to re-press keys the streamer is
    /// still holding (<c>HeldKeyRepress</c>). Exceptions from the handler are swallowed.
    /// </summary>
    public Action<IReadOnlyList<string>>? RestoreLinesSent { get; set; }

    public int PendingCount { get { lock (_lock) return _queue.Count; } }

    /// <summary>True while a setup-test change line is queued and not yet written.</summary>
    public bool SetupTestPending { get { lock (_lock) return _queue.Any(q => q.Test && q.Ticket is null); } }

    /// <summary>Queued lines plus restores that are sent but still have resends to go (not finished in the journal).</summary>
    public int OutstandingCount { get { lock (_lock) return _queue.Count + _tickets.Values.Count(t => !t.Queued); } }

    public void Run(string command)
    {
        if (!Ready || !IsAllowedCommand(command, _commandKey())) return;
        lock (_lock) _queue.Add((command, null, null, false));
    }

    public void Apply(string owner, string apply, string restore)
    {
        if (!Ready) return;
        var key = _commandKey();
        if (!IsAllowedCommand(apply, key) || !IsAllowedCommand(restore, key)) return;
        lock (_lock)
        {
            // apply == restore ("-attack", "-attack"): a release, not a hold; it must never hold back another owner's release.
            bool releaseOnly = apply == restore && restore.TrimStart().StartsWith('-');
            if (!_journal.AddRestore(owner, restore, releaseOnly)) return; // not journaled -> never applied
            _queue.Add((apply, null, null, false));
        }
    }

    public void SetCvars(string owner, IReadOnlyDictionary<string, string> values)
    {
        if (!Ready) return;
        SetCvarsCore(owner, values, test: false);
    }

    /// <summary>
    /// The setup test's way in (owner <see cref="SetupTestOwner"/>): like <see cref="SetCvars"/> but allowed before the
    /// streamer confirmed the command key (the test is how they find out it works). <see cref="Ready"/> stays false, so
    /// no effect can run, and the change is journaled and restored like any other. Before the confirmation ONLY these
    /// lines and the restore of this owner are sent; everything else (an old journal, a restore after a key change) waits,
    /// because pressing an unbound key would count the restore as sent and drop its journal entry. Returns false (nothing queued, nothing journaled) if the channel is
    /// not up or no cvar could be applied (unknown original).
    /// </summary>
    public bool SetupTest(IReadOnlyDictionary<string, string> values) => ChannelUp && SetCvarsCore(SetupTestOwner, values, test: true);

    private bool SetCvarsCore(string owner, IReadOnlyDictionary<string, string> values, bool test)
    {
        var current = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in values.Keys)
            if (CvarName().IsMatch(name)) current[name] = _cvars.Get(name);

        lock (_lock)
        {
            var originals = new List<KeyValuePair<string, string>>();
            var applied = new List<KeyValuePair<string, string>>();
            var lines = new List<string>();
            foreach (var (name, value) in values)
            {
                if (!current.TryGetValue(name, out var cur) || !IsSafeValue(value)) continue;
                var original = OriginalCvarCore(name, cur);
                if (original is null || !IsSafeValue(original)) continue; // can't be restored
                originals.Add(new(name, original));
                applied.Add(new(name, value));
                lines.Add(CvarLine(name, value));
            }
            if (lines.Count == 0) return false;
            if (!_journal.AddCvarOriginals(owner, originals, applied)) return false;
            foreach (var l in lines) _queue.Add((l, null, null, test));
            return true;
        }
    }

    public void SetBinds(string owner, IReadOnlyDictionary<string, string?> binds)
    {
        if (!Ready) return;
        var commandKey = _commandKey();
        var map = _binds();
        lock (_lock)
        {
            var applied = new List<KeyValuePair<string, string?>>();
            var originals = new List<KeyValuePair<string, string?>>();
            var lines = new List<string>();
            foreach (var (keyName, value) in binds)
            {
                if (!IsSafeValue(keyName) || keyName.Trim().Length == 0) continue;
                if (value is not null && !IsSafeValue(value)) continue;
                if (IsCommandKey(keyName, commandKey)) continue; // never break the channel itself
                var original = OriginalBindCore(keyName, map);
                if (original is not null && !IsSafeValue(original)) continue; // can't be restored safely
                originals.Add(new(keyName, original));
                applied.Add(new(keyName, value));
                lines.Add(BindLine(keyName, value));
            }
            if (lines.Count == 0) return;
            if (!_journal.AddBindOriginals(owner, originals, applied)) return;
            foreach (var l in lines) _queue.Add((l, null, null, false));
        }
    }

    public void Restore(string owner)
    {
        var commandKey = _commandKey();
        lock (_lock) RestoreCore(owner, commandKey);
    }

    public void RestoreAll()
    {
        var commandKey = _commandKey();
        lock (_lock)
        {
            foreach (var owner in _journal.ActiveOwners) RestoreCore(owner, commandKey);
            // Entries that were already restoring when the app last died.
            foreach (var key in _journal.Keys)
                if (!_tickets.ContainsKey(key) && _journal.Get(key) is { Restoring: true }) StartTicket(key, commandKey);
        }
    }

    public string? OriginalCvar(string name)
    {
        var current = _cvars.Get(name);
        lock (_lock) return OriginalCvarCore(name, current);
    }

    /// <summary>True while an active (not restoring) owner has changed the bind of <paramref name="keyName"/>. Lock-free here (the journal locks itself).</summary>
    public bool BindOverridden(string keyName) => _journal.BindHeldByActiveOwner(keyName);

    public string? OriginalBind(string keyName)
    {
        var map = _binds();
        lock (_lock) return OriginalBindCore(keyName, map);
    }

    /// <summary>Called from the app tick: re-queues due restores, then flushes the queue if allowed.</summary>
    public void Tick()
    {
        var now = _utcNow();
        bool channel = ChannelUp;
        bool ready = Ready;
        bool canSend = channel && _canSend();
        var commandKey = _commandKey();
        var cfgDir = _cfgDir();
        // A send counts as evidence while playing, or while GSI can't tell (then behaviour is as without GSI).
        bool trustworthy = _activity() != GameActivity.NotPlaying;
        bool tap = false;
        List<string>? genericRestores = null;

        lock (_lock)
        {
            bool risingEdge = canSend && !_prevCanSend;
            _prevCanSend = canSend;
            bool backToPlaying = trustworthy && !_prevTrustworthy;
            _prevTrustworthy = trustworthy;

            foreach (var t in _tickets.Values.ToList())
            {
                if (t.Queued) continue;
                bool due = t.AwaitingPlaying ? backToPlaying
                    : t.Sends == 1 ? now >= t.DueAt : t.Sends == 2 && (now >= t.DueAt || risingEdge);
                if (due) QueueTicket(t, commandKey);
            }

            if (canSend && commandKey is not null) tap = Flush(now, commandKey, cfgDir!, ready, trustworthy, out genericRestores);
        }

        if (!tap) return;
        _injector.Tap(commandKey!.Value, TapHoldMs);
        if (genericRestores is { Count: > 0 } && RestoreLinesSent is { } handler)
        {
            try { handler(genericRestores); }
            catch (Exception) { /* a bad handler must not break the channel */ }
        }
    }

    /// <summary>
    /// Writes queued lines to cmd.cfg; true if the command key must be tapped. Restore lines an active owner took over
    /// since they were queued (e.g. a resumed effect re-applied "+forward") are dropped here, not written.
    /// CS2 runs one exec as one input event and ignores every button command ("+x" / "-x") after the first in it
    /// ("'sprint' can't follow 'duck' in the same input event"), so a batch stops before a second button line; the
    /// rest stays queued, in order, for the next press. A ticket counts as sent once none of its lines is queued.
    /// </summary>
    private bool Flush(DateTime now, InputKey? commandKey, string cfgDir, bool ready, bool trustworthy, out List<string>? genericRestores)
    {
        genericRestores = null;
        if (_lastPress != DateTime.MinValue && now - _lastPress < MinPressGap) return false;

        var taken = new List<int>(); // queue indices handled by this flush (written or dropped)
        var write = new List<(string Line, Ticket? Ticket, string? Target, bool Test)>();
        bool button = false;
        for (int i = 0; i < _queue.Count; i++)
        {
            var q = _queue[i];
            if (!ready && !q.Test) continue; // not confirmed: only the setup test's lines go out, the rest stays queued
            if (q.Target is not null && HeldByActiveOwner(q.Target, commandKey)) { taken.Add(i); continue; }
            int buttons = ButtonStatements(q.Line);
            if (buttons > 0 && button) break; // CS2 would ignore it: next press
            if (buttons > 0) button = true;
            write.Add(q);
            taken.Add(i);
        }
        if (taken.Count == 0) return false;

        if (write.Count > 0)
        {
            var sb = new StringBuilder();
            foreach (var q in write) sb.Append(q.Line).Append('\n');
            // Written to a temp file in the same folder (cfg\cs2chaos), then moved over cmd.cfg: CS2 never execs a
            // truncated or half-written file.
            var path = Path.Combine(cfgDir, ConsoleSetup.Folder, ConsoleSetup.File);
            var tmp = path + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                File.Move(tmp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                return false; // keep the queue, retry next tick
            }
            _lastPress = now;
            genericRestores = write.Where(q => q.Target?.StartsWith(CmdTarget, StringComparison.Ordinal) == true)
                .Select(q => q.Line).ToList();
        }

        // Tickets count as sent even if all their lines were dropped: the active owner will restore those itself.
        var touched = taken.Select(i => _queue[i].Ticket).OfType<Ticket>().Distinct().ToList();
        for (int k = taken.Count - 1; k >= 0; k--) _queue.RemoveAt(taken[k]);
        foreach (var t in touched)
        {
            if (_queue.Any(q => q.Ticket == t)) continue; // lines left for a later press
            t.Queued = false;
            t.Sends++;
            // The setup test is exempt: its change and restore travel the same channel in the same state, and it is cosmetic.
            if (trustworthy || t.Test) t.Trusted = true;
            if (t.Sends == 1) { t.FirstSentAt = now; t.DueAt = now + ResendDelay; }
            else if (t.Sends == 2) t.DueAt = t.FirstSentAt + ThirdSendDelay;
            else if (t.Trusted) Finish(t);
            else t.AwaitingPlaying = true; // every send may have hit a menu: keep it, resend once playing
        }
        return write.Count > 0;
    }

    /// <summary>Statements of <paramref name="line"/> that are button commands ("+duck", "-attack"), split on ';'.</summary>
    public static int ButtonStatements(string line)
    {
        int n = 0;
        foreach (var statement in line.Split(';'))
        {
            var t = statement.TrimStart();
            if (t.Length > 1 && (t[0] == '+' || t[0] == '-') && char.IsLetter(t[1])) n++;
        }
        return n;
    }

    private void RestoreCore(string owner, InputKey? commandKey)
    {
        var key = _journal.Retire(owner);
        if (key is not null) StartTicket(key, commandKey);
    }

    private void StartTicket(string journalKey, InputKey? commandKey)
    {
        var e = _journal.Get(journalKey);
        if (e is null) return;
        var lines = new List<(string, string?)>();
        foreach (var (name, value) in e.CvarOriginals)
            if (CvarName().IsMatch(name) && IsSafeValue(value)) lines.Add((CvarLine(name, value), "cvar:" + name));
        foreach (var (keyName, value) in e.BindOriginals)
            if (IsSafeValue(keyName) && (value is null || IsSafeValue(value)) && !IsCommandKey(keyName, commandKey))
                lines.Add((BindLine(keyName, value), "bind:" + keyName));
        // Generic restores ("-attack") last: a release journaled for a rebind runs after the bind is put back.
        foreach (var c in e.RestoreCommands)
            if (IsAllowedCommand(c, commandKey)) lines.Add((c, CmdTarget + c));

        var t = new Ticket { JournalKey = journalKey, Lines = lines, Test = IsTestKey(journalKey) };
        _tickets[journalKey] = t;
        QueueTicket(t, commandKey);
    }

    /// <summary>Queues the ticket's lines minus those an active owner has taken over; finishes it if none are left.</summary>
    private void QueueTicket(Ticket t, InputKey? commandKey)
    {
        var lines = t.Lines.Where(l => l.Target is null || !HeldByActiveOwner(l.Target, commandKey)).ToList();
        if (lines.Count == 0) { Finish(t); return; }
        t.Queued = true;
        t.DueAt = DateTime.MaxValue;
        foreach (var l in lines) _queue.Add((l.Line, t, l.Target, t.Test));
    }

    /// <summary>Journal keys of the test are "console_test" or "console_test" + a marker + id (see RestoreJournal.Retire).</summary>
    private static bool IsTestKey(string key) => key == SetupTestOwner || (key.StartsWith(SetupTestOwner, StringComparison.Ordinal) && !char.IsLetterOrDigit(key[SetupTestOwner.Length]) && key[SetupTestOwner.Length] != '_');

    private const string CmdTarget = "cmd:";

    private void Finish(Ticket t)
    {
        _tickets.Remove(t.JournalKey);
        _journal.Finish(t.JournalKey);
    }

    /// <summary>
    /// True if sending the restore line for <paramref name="target"/> now would undo an active owner's change:
    /// the cvar/key is journaled by an active owner, or (generic) an active owner journaled the same restore command.
    /// </summary>
    private bool HeldByActiveOwner(string target, InputKey? commandKey)
    {
        if (target.StartsWith(CmdTarget, StringComparison.Ordinal)) return _journal.RestoreHeldByActiveOwner(target[CmdTarget.Length..]);
        var name = target[5..];
        if (target.StartsWith("cvar:", StringComparison.Ordinal)) return _journal.CvarHeldByActiveOwner(name);
        return IsCommandKey(name, commandKey) || _journal.BindHeldByActiveOwner(name);
    }

    private string? OriginalCvarCore(string name, string? current) =>
        _journal.TryCvarOriginal(name, current, out var v) ? v : current;

    private string? OriginalBindCore(string keyName, BindMap map)
    {
        var current = map.RawBindings.TryGetValue(keyName, out var raw) && !raw.Equals("<unbound>", StringComparison.OrdinalIgnoreCase)
            ? raw
            : null;
        return _journal.TryBindOriginal(keyName, current, out var v) ? v : current;
    }

    private static bool IsCommandKey(string keyName, InputKey? commandKey) =>
        commandKey is not null && KeyNames.FromCs2(keyName.Trim().Trim('"')) == commandKey;

    /// <summary>
    /// A single line that does not contain <c>unbindall</c> and does not bind/unbind the command key in any of its
    /// <c>;</c>-separated statements (split ignoring quotes, which only makes the check stricter).
    /// </summary>
    private static bool IsAllowedCommand(string command, InputKey? commandKey)
    {
        if (!IsSafeLine(command)) return false;
        if (command.Contains("unbindall", StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var statement in command.Split(';'))
        {
            var tokens = statement.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => t.Trim('"')).Where(t => t.Length > 0).ToArray();
            if (tokens.Length < 2) continue;
            bool binds = tokens[0].Equals("bind", StringComparison.OrdinalIgnoreCase) || tokens[0].Equals("unbind", StringComparison.OrdinalIgnoreCase);
            if (binds && IsCommandKey(tokens[1], commandKey)) return false;
        }
        return true;
    }

    private static string CvarLine(string name, string value) => $"{name} \"{value}\"";

    private static string BindLine(string keyName, string? value) =>
        value is null ? $"unbind \"{keyName}\"" : $"bind \"{keyName}\" \"{value}\"";

    private static bool IsSafeLine(string s) =>
        !string.IsNullOrWhiteSpace(s) && s.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;

    private static bool IsSafeValue(string s) => s.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) < 0;

    [GeneratedRegex("^[A-Za-z0-9_]+$")]
    private static partial Regex CvarName();
}
