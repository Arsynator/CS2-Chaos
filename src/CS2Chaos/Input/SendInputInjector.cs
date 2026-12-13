using System.Runtime.InteropServices;
using System.Threading.Channels;
using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>
/// SendInput-based injector. Every call is queued to a single consumer thread, so callers (including the
/// hook thread) never block on SendInput. Every synthesized event carries <see cref="Tag"/> in dwExtraInfo
/// so the hooks can recognise and pass their own input.
/// </summary>
public sealed class SendInputInjector : IInjector, IDisposable
{
    public const nuint Tag = 0x0C5C4A05;

    private readonly Func<Native.INPUT[], uint> _send;
    private int _sendFailures;
    private volatile string? _lastSendError;
    private int _nativeError; // worker thread: Win32 error captured right after a native SendInput
    private readonly Channel<Action> _queue = Channel.CreateUnbounded<Action>(
        new UnboundedChannelOptions { SingleReader = true, AllowSynchronousContinuations = false });
    private readonly Thread _worker;

    // Worker-thread only: held key -> generation of the Down that pressed it (lets a Tap's delayed Up
    // know whether the key was re-pressed or released in the meantime).
    private readonly Dictionary<InputKey, long> _held = new();
    // Worker-thread only: buttons in _held only because RepressButton pressed them for the user (not a tap of ours).
    private readonly HashSet<InputKey> _repressed = new();
    private long _generation;

    // Mouse moves are coalesced so the hook thread never allocates: it adds to the pending delta and
    // queues the cached flush action only if one is not already queued.
    private readonly object _moveLock = new();
    private readonly Action _flushMove;
    private int _pendingDx, _pendingDy;
    private bool _movePending;

    // Mouse pacing: effects move the mouse once per app tick (50 ms), which CS2 shows as visible hops. With a spread
    // set, MoveMouse only adds to a glide amount and the pacer thread hands it out in ~2 ms slices, each slice taking
    // the share elapsed/spread of what is left (smooth exponential easing, total exact up to sub-count remainders).
    private readonly TimeSpan _moveSpread;
    private readonly Thread? _pacer;
    private readonly AutoResetEvent _glideWake = new(false);
    private double _glideDx, _glideDy;   // under _moveLock: still to hand out
    private double _slipDx, _slipDy;     // pacer thread only: sub-count remainders
    private volatile bool _stopPacer;

    private int _disposed;

    /// <summary>How long one MoveMouse call is spread over by the real injector: the app's tick period.</summary>
    public static readonly TimeSpan DefaultMoveSpread = TimeSpan.FromMilliseconds(50);

    /// <summary>Injects through the real SendInput, with mouse moves spread over <see cref="DefaultMoveSpread"/>.</summary>
    public SendInputInjector() : this(null, DefaultMoveSpread) { }

    /// <summary>Test hook: captures every batch; all sends count as successful. Mouse moves are sent at once.</summary>
    public SendInputInjector(Action<Native.INPUT[]> send)
        : this(b => { send(b); return (uint)b.Length; }, TimeSpan.Zero) { }

    /// <summary>Test hook: as above, with mouse moves spread over <paramref name="moveSpread"/>.</summary>
    public SendInputInjector(Action<Native.INPUT[]> send, TimeSpan moveSpread)
        : this(b => { send(b); return (uint)b.Length; }, moveSpread) { }

    /// <summary>Test hook: <paramref name="send"/> returns how many inputs were "sent", like SendInput.</summary>
    public SendInputInjector(Func<Native.INPUT[], uint> send) : this(send, TimeSpan.Zero) { }

    private SendInputInjector(Func<Native.INPUT[], uint>? send, TimeSpan moveSpread)
    {
        _send = send ?? SendNative;
        _flushMove = FlushMove;
        _moveSpread = moveSpread;
        _worker = new Thread(Run) { IsBackground = true, Name = "CS2Chaos injector" };
        _worker.Start();
        if (moveSpread > TimeSpan.Zero)
        {
            _pacer = new Thread(Pace) { IsBackground = true, Name = "CS2Chaos mouse pacer", Priority = ThreadPriority.AboveNormal };
            _pacer.Start();
        }
    }

    public void Down(InputKey k) => Enqueue(() => DoDown(k));

    public void Up(InputKey k) => Enqueue(() => DoUp(k));

    public void Tap(InputKey k, int holdMs)
    {
        if (k.Kind == InputKind.Wheel) { Enqueue(() => Send(Build(k, down: true))); return; }

        Enqueue(() =>
        {
            var gen = DoDown(k);
            _ = Task.Delay(Math.Max(0, holdMs)).ContinueWith(_ => Enqueue(() =>
            {
                if (_held.TryGetValue(k, out var g) && g == gen) DoUp(k);
            }), TaskScheduler.Default);
        });
    }

    public void Restore(InputKey k) => Enqueue(() =>
    {
        if (k.Kind == InputKind.Wheel) return; // a wheel tick is never "held"
        // The physical key owns the state from here: untracked, so ReleaseAll leaves it alone and a pending
        // Tap's delayed Up (generation check) does not cut it short.
        _held.Remove(k);
        _repressed.Remove(k);
        Send(Build(k, down: true));
    });

    public void RepressButton(InputKey k, Func<InputKey, bool> stillDown) => Enqueue(() =>
    {
        if (k.Kind != InputKind.MouseButton) return;
        // Checked here, on the worker, after every earlier queued event went out: a button this injector holds for a
        // tap or Down of its own is "down" because of us. One held only by an earlier re-press is the user's again.
        if (_held.ContainsKey(k) && !_repressed.Contains(k)) return;
        if (!stillDown(k))
        {
            // Released since: forget the earlier re-press (ReleaseAll then sends nothing for it).
            if (_repressed.Remove(k)) _held.Remove(k);
            return;
        }
        DoUp(k);
        DoDown(k); // tracked: ReleaseAll can let go of it
        _repressed.Add(k);
    });

    public void MoveMouse(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return;
        if (_pacer is not null)
        {
            lock (_moveLock) { _glideDx += dx; _glideDy += dy; }
            _glideWake.Set();
            return;
        }
        SendMoveNow(dx, dy);
    }

    /// <summary>Adds to the coalesced pending move and queues its flush on the worker (non-blocking).</summary>
    private void SendMoveNow(int dx, int dy)
    {
        lock (_moveLock)
        {
            _pendingDx += dx;
            _pendingDy += dy;
            if (_movePending) return;
            _movePending = true;
        }
        if (!_queue.Writer.TryWrite(_flushMove))
            lock (_moveLock) _movePending = false;
    }

    public void ReleaseAll() => Enqueue(() =>
    {
        lock (_moveLock) { _glideDx = 0; _glideDy = 0; } // panic/stop all: no leftover glide
        if (_held.Count == 0) return;
        var ups = new Native.INPUT[_held.Count];
        int i = 0;
        foreach (var k in _held.Keys) ups[i++] = Build(k, down: false);
        _held.Clear();
        _repressed.Clear();
        Send(ups);
    });

    /// <summary>Releases everything held, drains the queue and stops the worker thread.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stopPacer = true;
        _glideWake.Set();
        _pacer?.Join(TimeSpan.FromSeconds(1));
        ReleaseAll();
        _queue.Writer.TryComplete();
        _worker.Join(TimeSpan.FromSeconds(2));
    }

    private void Enqueue(Action a) => _queue.Writer.TryWrite(a);

    private void Run()
    {
        var reader = _queue.Reader;
        while (reader.WaitToReadAsync().AsTask().GetAwaiter().GetResult())
        {
            while (reader.TryRead(out var action))
            {
                try { action(); }
                catch { /* a failed send must not kill the worker */ }
            }
        }
    }

    /// <summary>Pacer thread: sleeps until a glide arrives, then hands it out in short slices until it is used up.</summary>
    private void Pace()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!_stopPacer)
        {
            _glideWake.WaitOne();
            if (_stopPacer) break;
            bool fineTimer = Native.TimeBeginPeriod(1) == 0; // 1 ms sleeps while gliding only
            try
            {
                var last = clock.Elapsed;
                while (!_stopPacer)
                {
                    Thread.Sleep(2);
                    var now = clock.Elapsed;
                    double share = Math.Min(1, (now - last).TotalMilliseconds / _moveSpread.TotalMilliseconds);
                    last = now;
                    double x, y;
                    bool idle;
                    lock (_moveLock)
                    {
                        x = _glideDx * share;
                        y = _glideDy * share;
                        _glideDx -= x;
                        _glideDy -= y;
                        idle = Math.Abs(_glideDx) < 0.05 && Math.Abs(_glideDy) < 0.05;
                        if (idle) { x += _glideDx; y += _glideDy; _glideDx = 0; _glideDy = 0; }
                    }
                    _slipDx += x;
                    _slipDy += y;
                    int ix = (int)Math.Round(_slipDx), iy = (int)Math.Round(_slipDy);
                    _slipDx -= ix;
                    _slipDy -= iy;
                    if (ix != 0 || iy != 0) SendMoveNow(ix, iy);
                    if (idle) break;
                }
            }
            finally
            {
                if (fineTimer) Native.TimeEndPeriod(1);
            }
        }
    }

    private long DoDown(InputKey k)
    {
        if (k.Kind == InputKind.Wheel) { Send(Build(k, down: true)); return 0; }
        var gen = ++_generation;
        _held[k] = gen;
        _repressed.Remove(k); // a Down of ours from here on (RepressButton re-adds it)
        Send(Build(k, down: true));
        return gen;
    }

    private void DoUp(InputKey k)
    {
        if (k.Kind == InputKind.Wheel) return; // a wheel tick has no Up
        _held.Remove(k);
        _repressed.Remove(k);
        Send(Build(k, down: false));
    }

    private void FlushMove()
    {
        int dx, dy;
        lock (_moveLock)
        {
            dx = _pendingDx; dy = _pendingDy;
            _pendingDx = 0; _pendingDy = 0;
            _movePending = false;
        }
        if (dx == 0 && dy == 0) return;

        var input = new Native.INPUT { type = Native.INPUT_MOUSE };
        input.U.mi = new Native.MOUSEINPUT { dx = dx, dy = dy, dwFlags = Native.MOUSEEVENTF_MOVE, dwExtraInfo = Tag };
        Send(input);
    }

    /// <summary>Number of SendInput calls that injected fewer inputs than asked (e.g. blocked by UIPI).</summary>
    public int SendFailures => Volatile.Read(ref _sendFailures);

    /// <summary>Description of the most recent send failure, or null if none happened.</summary>
    public string? LastSendError => _lastSendError;

    private void Send(params Native.INPUT[] inputs)
    {
        _nativeError = 0;
        uint sent = _send(inputs);
        if (sent >= inputs.Length) return;

        Interlocked.Increment(ref _sendFailures);
        _lastSendError = _nativeError != 0
            ? $"SendInput injected {sent}/{inputs.Length} inputs: Win32 error {_nativeError} ({new System.ComponentModel.Win32Exception(_nativeError).Message})"
            : $"SendInput injected {sent}/{inputs.Length} inputs (no Win32 error code; often UIPI: target runs elevated)";
    }

    private uint SendNative(Native.INPUT[] inputs)
    {
        uint sent = Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>());
        if (sent < inputs.Length) _nativeError = Marshal.GetLastWin32Error();
        return sent;
    }

    internal static Native.INPUT Build(InputKey k, bool down)
    {
        var input = new Native.INPUT();
        switch (k.Kind)
        {
            case InputKind.Key:
            {
                uint flags = Native.KEYEVENTF_SCANCODE;
                if ((k.Code & 0xFF00) == 0xE000) flags |= Native.KEYEVENTF_EXTENDEDKEY;
                if (!down) flags |= Native.KEYEVENTF_KEYUP;
                input.type = Native.INPUT_KEYBOARD;
                input.U.ki = new Native.KEYBDINPUT { wScan = (ushort)(k.Code & 0xFF), dwFlags = flags, dwExtraInfo = Tag };
                break;
            }
            case InputKind.MouseButton:
            {
                var (flags, data) = k.Code switch
                {
                    1 => (down ? Native.MOUSEEVENTF_LEFTDOWN : Native.MOUSEEVENTF_LEFTUP, 0),
                    2 => (down ? Native.MOUSEEVENTF_RIGHTDOWN : Native.MOUSEEVENTF_RIGHTUP, 0),
                    3 => (down ? Native.MOUSEEVENTF_MIDDLEDOWN : Native.MOUSEEVENTF_MIDDLEUP, 0),
                    4 => (down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP, Native.XBUTTON1),
                    5 => (down ? Native.MOUSEEVENTF_XDOWN : Native.MOUSEEVENTF_XUP, Native.XBUTTON2),
                    _ => throw new ArgumentOutOfRangeException(nameof(k), k, "Mouse button must be 1-5."),
                };
                input.type = Native.INPUT_MOUSE;
                input.U.mi = new Native.MOUSEINPUT { mouseData = data, dwFlags = flags, dwExtraInfo = Tag };
                break;
            }
            case InputKind.Wheel:
                input.type = Native.INPUT_MOUSE;
                input.U.mi = new Native.MOUSEINPUT
                {
                    mouseData = Math.Sign(k.Code) * Native.WHEEL_DELTA,
                    dwFlags = Native.MOUSEEVENTF_WHEEL,
                    dwExtraInfo = Tag,
                };
                break;
        }
        return input;
    }
}
