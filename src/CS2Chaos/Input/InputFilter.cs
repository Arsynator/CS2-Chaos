using CS2Chaos.Binds;

namespace CS2Chaos.Input;

public enum KeyVerdict { Pass, Block, Panic, Shield }

/// <summary>
/// Pure decision logic for the low-level keyboard hook. Effects (other threads) add/remove key blocks;
/// the hook callback asks for a verdict. One lock guards all state; the per-event path does not allocate.
/// </summary>
public sealed class InputFilter
{
    private static readonly InputKey Escape = InputKey.Scan(0x01);

    private PanicChord _panic; // guarded by _lock
    private readonly object _lock = new();

    private readonly HashSet<InputKey> _physical = new();
    private readonly Dictionary<InputKey, int> _blockCounts = new();
    private readonly Dictionary<object, HashSet<InputKey>> _blocksByOwner = new();

    public InputFilter(PanicChord panic) => _panic = panic;

    /// <summary>
    /// Switches the panic chord in place (the hooks and running effects keep this filter instance).
    /// Existing blocks are kept; the panic check runs before the block check, so the new chord fires
    /// even if its key happens to be blocked by an effect that is already running.
    /// </summary>
    public void SetPanicChord(PanicChord panic)
    {
        ArgumentNullException.ThrowIfNull(panic);
        lock (_lock) _panic = panic;
    }

    public bool HasAnyEffect
    {
        get { lock (_lock) return _blockCounts.Count > 0; }
    }

    /// <summary>
    /// Drops every owner's blocks at once (panic). Returns nothing: physically held
    /// keys are deliberately not re-pressed, the streamer presses them again.
    /// </summary>
    public void ClearEffects()
    {
        lock (_lock)
        {
            _blockCounts.Clear();
            _blocksByOwner.Clear();
            _capture = null;
            _captureOwner = null;
            _delay = null;
            _delayOwner = null;
        }
    }

    public bool IsPhysicallyDown(InputKey k)
    {
        lock (_lock) return _physical.Contains(k);
    }

    /// <summary>True while any owner blocks the key.</summary>
    public bool IsBlocked(InputKey k)
    {
        lock (_lock) return _blockCounts.ContainsKey(k);
    }

    /// <summary>
    /// Forgets every physically-held key. Windows can drop key-ups for low-level hooks (secure desktop,
    /// elevated windows), so the app calls this when CS2 regains focus to avoid re-pressing a stale key.
    /// </summary>
    public void ClearPhysical()
    {
        lock (_lock) _physical.Clear();
    }

    public KeyVerdict OnInput(InputKey key, bool down, bool injected) => OnInput(key, down, injected, 0);

    /// <param name="vk">The key's virtual-key code (layout-aware letters and digits), handed to a capture.</param>
    public KeyVerdict OnInput(InputKey key, bool down, bool injected, int vk)
    {
        if (injected) return KeyVerdict.Pass;

        lock (_lock)
        {
            bool repeat = false;
            if (key.Kind != InputKind.Wheel)
            {
                if (down) repeat = !_physical.Add(key); else _physical.Remove(key);
            }

            if (down && key == _panic.Key && ModifiersSatisfied(_panic))
                return KeyVerdict.Panic;

            if (down && !repeat && _shield is { } shield && key == shield.Key && ModifiersSatisfied(shield))
                return KeyVerdict.Shield;

            // A capture (quick-time event) takes every key press; releases still reach the game, so a key held when the
            // capture began is let go normally. Escape stays with the game.
            if (_capture is not null && down && key != Escape)
            {
                if (!repeat) _capture(vk); // autorepeat of a held key is not a press
                return KeyVerdict.Block;
            }

            if (_blockCounts.Count > 0 && _blockCounts.ContainsKey(key))
                return KeyVerdict.Block;

            // A delay (Input Lag) takes keyboard presses and releases and sends them again later; autorepeat of a key it
            // already sent down is just swallowed. Escape stays with the game.
            if (_delay is not null && key.Kind == InputKind.Key && key != Escape)
            {
                if (!(down && repeat)) _delay(key, down);
                return KeyVerdict.Block;
            }

            return KeyVerdict.Pass;
        }
    }

    private Action<InputKey, bool>? _delay;
    private object? _delayOwner;

    /// <summary>
    /// Hands every keyboard press and release (on the hook thread: keep <paramref name="onKey"/> to a queue add) to
    /// <paramref name="owner"/> instead of the game until <see cref="EndDelay"/>; the owner injects them itself. False
    /// when someone else has it. Blocks and captures still come first.
    /// </summary>
    public bool BeginDelay(object owner, Action<InputKey, bool> onKey)
    {
        lock (_lock)
        {
            if (_delayOwner is not null && !ReferenceEquals(_delayOwner, owner)) return false;
            _delayOwner = owner;
            _delay = onKey;
            return true;
        }
    }

    public void EndDelay(object owner)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_delayOwner, owner)) return;
            _delayOwner = null;
            _delay = null;
        }
    }

    public bool DelayedByOther(object owner)
    {
        lock (_lock) return _delayOwner is not null && !ReferenceEquals(_delayOwner, owner);
    }

    private Action<int>? _capture;
    private object? _captureOwner;

    /// <summary>
    /// Sends every key press (its virtual-key code, on the hook thread: keep <paramref name="onPress"/> to a queue add)
    /// to <paramref name="owner"/> instead of the game until <see cref="EndCapture"/>. False when someone else has it.
    /// </summary>
    public bool BeginCapture(object owner, Action<int> onPress)
    {
        lock (_lock)
        {
            if (_captureOwner is not null && !ReferenceEquals(_captureOwner, owner)) return false;
            _captureOwner = owner;
            _capture = onPress;
            return true;
        }
    }

    public void EndCapture(object owner)
    {
        lock (_lock)
        {
            if (!ReferenceEquals(_captureOwner, owner)) return;
            _captureOwner = null;
            _capture = null;
        }
    }

    /// <summary>Someone other than <paramref name="owner"/> holds the capture.</summary>
    public bool CapturedByOther(object owner)
    {
        lock (_lock) return _captureOwner is not null && !ReferenceEquals(_captureOwner, owner);
    }

    private bool ModifiersSatisfied(PanicChord c) =>
        (!c.Ctrl || _physical.Contains(InputKey.Scan(0x1D)) || _physical.Contains(InputKey.Scan(0xE01D))) &&
        (!c.Alt || _physical.Contains(InputKey.Scan(0x38)) || _physical.Contains(InputKey.Scan(0xE038))) &&
        (!c.Shift || _physical.Contains(InputKey.Scan(0x2A)) || _physical.Contains(InputKey.Scan(0x36)));

    private PanicChord? _shield;

    /// <summary>The Streamer's Shield chord (null: none). Its press is swallowed and reported as <see cref="KeyVerdict.Shield"/>.</summary>
    public void SetShieldChord(PanicChord? chord)
    {
        lock (_lock) _shield = chord;
    }

    // Injector calls made under _lock: IInjector is non-blocking (SendInputInjector only enqueues to its worker), so
    // enqueueing inside the lock is cheap and makes "check held/blocked + enqueue" atomic against other threads'
    // AddBlock/RemoveBlocks/Repress. Without it a block could slip between a repress's check and its Down.

    /// <summary>
    /// Blocks keys for an owner. Returns keys newly blocked that are physically held. With <paramref name="releaseHeld"/>
    /// their Up is enqueued under the filter lock (preferred); without it the caller must inject the Up itself.
    /// </summary>
    public IReadOnlyList<InputKey> AddBlock(object owner, IEnumerable<InputKey> keys, IInjector? releaseHeld = null)
    {
        var release = new List<InputKey>();
        lock (_lock)
        {
            if (!_blocksByOwner.TryGetValue(owner, out var owned))
                _blocksByOwner[owner] = owned = new HashSet<InputKey>();

            foreach (var k in keys)
            {
                if (k == Escape || k == _panic.Key) continue;
                if (!owned.Add(k)) continue;
                _blockCounts.TryGetValue(k, out var n);
                _blockCounts[k] = n + 1;
                if (n == 0 && _physical.Contains(k)) release.Add(k);
            }
            if (releaseHeld is not null)
                foreach (var k in release) releaseHeld.Up(k);
        }
        return release;
    }

    /// <summary>Removes an owner's blocks. Returns keys no longer blocked that are still physically held (caller injects Down).</summary>
    public IReadOnlyList<InputKey> RemoveBlocks(object owner) => RemoveBlocks(owner, null);

    /// <summary>
    /// Removes an owner's blocks. Returns keys no longer blocked that are still physically held; with
    /// <paramref name="repressHeld"/> they are re-pressed untracked (<see cref="IInjector.Restore"/>) under the filter lock.
    /// </summary>
    public IReadOnlyList<InputKey> RemoveBlocks(object owner, IInjector? repressHeld)
    {
        var repress = new List<InputKey>();
        lock (_lock)
        {
            if (!_blocksByOwner.Remove(owner, out var owned)) return repress;
            foreach (var k in owned)
            {
                var n = _blockCounts[k] - 1;
                if (n > 0) { _blockCounts[k] = n; continue; }
                _blockCounts.Remove(k);
                if (_physical.Contains(k)) repress.Add(k);
            }
            if (repressHeld is not null)
                foreach (var k in repress) repressHeld.Restore(k);
        }
        return repress;
    }

    /// <summary>
    /// For each key that is physically held and not blocked by anyone: enqueues Up then an untracked Down
    /// (<see cref="IInjector.Restore"/>), atomically with respect to <see cref="AddBlock"/>. The Up makes the game see a
    /// fresh press (a lone Down on a key it still considers down is an autorepeat). Injected events don't change the
    /// physical state. Returns the keys re-pressed.
    /// </summary>
    public IReadOnlyList<InputKey> RepressIfHeldAndUnblocked(IEnumerable<InputKey> keys, IInjector injector)
    {
        var done = new List<InputKey>();
        lock (_lock)
        {
            foreach (var k in keys)
            {
                if (done.Contains(k) || !_physical.Contains(k) || _blockCounts.ContainsKey(k)) continue;
                injector.Up(k);
                injector.Restore(k);
                done.Add(k);
            }
        }
        return done;
    }
}
