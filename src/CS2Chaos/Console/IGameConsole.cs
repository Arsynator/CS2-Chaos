namespace CS2Chaos.Console;

/// <summary>
/// Sends commands to CS2's own console: lines are written to <c>cfg/cs2chaos/cmd.cfg</c> and the command key
/// (bound once by the streamer to <c>exec cs2chaos/cmd</c>) is tapped. Every change is journaled to disk before it
/// is queued so it can be undone after a stop, a panic or a crash. Never blocks; thread-safe.
/// </summary>
public interface IGameConsole
{
    /// <summary>Cfg dir known AND command key parsed AND user confirmed the console setup.</summary>
    bool Ready { get; }

    /// <summary>
    /// Null when <see cref="Ready"/>; else why not, for the panel and effect availability:
    /// "restore journal unreadable" (journal failed closed) or "command key not set up".
    /// </summary>
    string? UnavailableReason { get; }

    /// <summary>
    /// Fire-and-forget command, nothing to restore. Refused: line breaks, <c>unbindall</c>, and bind/unbind of the
    /// command key (the same rules apply to both lines of <see cref="Apply"/>).
    /// </summary>
    void Run(string command);

    /// <summary>
    /// Generic change (e.g. +duck / -duck): journals <paramref name="restore"/> first, then queues <paramref name="apply"/>.
    /// <paramref name="restore"/> MUST be idempotent (a "-x" release or a set-to-value), never a toggle such as
    /// <c>switchhands</c>: restore lines are sent up to three times and may be skipped while an active owner holds the
    /// same command, so a toggle would end in a random state. Use <see cref="SetCvars"/> for toggled settings.
    /// </summary>
    void Apply(string owner, string apply, string restore);

    /// <summary>Journals each cvar's original, then queues <c>name "value"</c>. Cvars without a known original or with unsafe text are skipped.</summary>
    void SetCvars(string owner, IReadOnlyDictionary<string, string> values);

    /// <summary>Key name -> raw value (null = unbind). Journals originals; keys whose new or original value contains a quote are skipped.</summary>
    void SetBinds(string owner, IReadOnlyDictionary<string, string?> binds);

    /// <summary>
    /// Queues all restores for <paramref name="owner"/> (sent three times; lines for cvars/keys an active owner has
    /// taken over are left out). After the last send the entry's originals move to the journal baseline.
    /// </summary>
    void Restore(string owner);

    /// <summary><see cref="Restore"/> for every journaled owner, including entries loaded from disk.</summary>
    void RestoreAll();

    /// <summary>Journaled original (any owner, then the baseline), else the value from the cvar snapshot (null if unknown).</summary>
    string? OriginalCvar(string name);

    /// <summary>Journaled original (any owner, then the baseline), else the current raw bind; null = unbound.</summary>
    string? OriginalBind(string keyName);

    /// <summary>Command lines queued and not yet written to cmd.cfg.</summary>
    int PendingCount { get; }
}
