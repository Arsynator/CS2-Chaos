using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>
/// Synthesizes input. All calls are non-blocking and thread-safe; the work happens on the injector's own thread.
/// Implementations MUST stay non-blocking (just enqueue): <see cref="InputFilter"/> calls them while holding its lock.
/// </summary>
public interface IInjector
{
    /// <summary>Presses a key and tracks it as held by this injector (<see cref="ReleaseAll"/> releases it).</summary>
    void Down(InputKey k);
    void Up(InputKey k);
    /// <summary>
    /// Down now, Up after <paramref name="holdMs"/>. A wheel tap is a single wheel tick.
    /// Tapping a key that is already held via <see cref="Down"/> releases it early: the tap's Up ends the hold.
    /// </summary>
    void Tap(InputKey k, int holdMs);
    /// <summary>
    /// Re-presses a key the user is still physically holding (after a block ends). Sends Down but does not
    /// track the key as held by this injector, so <see cref="ReleaseAll"/> never releases it: the user's own
    /// key-up does. Forgets any earlier tracked hold of the key.
    /// </summary>
    void Restore(InputKey k);
    /// <summary>
    /// Re-presses a mouse button the user is still holding after a console "-action" released it: on the injector's
    /// own thread, if this injector does not hold the button for a tap or Down of its own (an earlier re-press does
    /// not count, so every release gets its re-press) and
    /// <paramref name="stillDown"/> still says it is down, sends Up then Down. The Down is tracked, so
    /// <see cref="ReleaseAll"/> (panic, stop all) can always let go of it; the user's own release ends it otherwise.
    /// </summary>
    void RepressButton(InputKey k, Func<InputKey, bool> stillDown);
    /// <summary>Relative mouse move (consecutive calls may be coalesced).</summary>
    void MoveMouse(int dx, int dy);
    /// <summary>Sends Up for every key/button this injector currently holds (not for restored keys).</summary>
    void ReleaseAll();
}
