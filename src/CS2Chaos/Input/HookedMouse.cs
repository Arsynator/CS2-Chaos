using System.Runtime.InteropServices;
using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>
/// Which mouse buttons are held, from low-level mouse hook messages. Our own injected clicks are ignored, so this is
/// what the streamer holds. Thread-safe: the hook thread writes, the app tick reads.
/// </summary>
public sealed class MouseButtonState
{
    public const int WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
    public const int WM_RBUTTONDOWN = 0x0204, WM_RBUTTONUP = 0x0205;
    public const int WM_MBUTTONDOWN = 0x0207, WM_MBUTTONUP = 0x0208;
    public const int WM_XBUTTONDOWN = 0x020B, WM_XBUTTONUP = 0x020C;

    private int _bits;

    /// <summary>One hook message. <paramref name="mouseData"/>'s high word names the X button (1 or 2).</summary>
    public void OnMessage(int message, uint mouseData, bool ownInjection)
    {
        if (ownInjection) return;
        int button = message switch
        {
            WM_LBUTTONDOWN or WM_LBUTTONUP => 1,
            WM_RBUTTONDOWN or WM_RBUTTONUP => 2,
            WM_MBUTTONDOWN or WM_MBUTTONUP => 3,
            WM_XBUTTONDOWN or WM_XBUTTONUP => (mouseData >> 16) switch { 1 => 4, 2 => 5, _ => 0 },
            _ => 0,
        };
        if (button == 0) return;
        int bit = 1 << button;
        bool down = message is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN;
        if (down) Interlocked.Or(ref _bits, bit);
        else Interlocked.And(ref _bits, ~bit);
    }

    public bool IsDown(InputKey button) =>
        button.Kind == InputKind.MouseButton && button.Code is >= 1 and <= 5 && (Volatile.Read(ref _bits) & (1 << button.Code)) != 0;

    /// <summary>Forget everything (the hook is going away and won't see the releases).</summary>
    public void Clear() => Volatile.Write(ref _bits, 0);
}

/// <summary>
/// <see cref="IPhysicalMouse"/> from a low-level mouse hook. GetAsyncKeyState doesn't see the mouse buttons while CS2
/// has focus; the hook does, because it runs before CS2's raw input. The hook costs a little on every mouse move, so
/// it is only installed while something asks (Pogo, Spray Only, a held-button re-press) and removed
/// <see cref="IdleAfter"/> after the last question. A button already held when the hook goes in counts from its next
/// press. If the hook can't be installed it falls back to GetAsyncKeyState.
/// </summary>
public sealed class HookedMouse : IPhysicalMouse, IDisposable
{
    public static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(3);
    private const int WH_MOUSE_LL = 14, WM_MOUSEMOVE = 0x0200;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public Native.POINT pt;
        public uint mouseData, flags, time;
        public nuint dwExtraInfo;
    }

    private readonly MouseButtonState _state = new();
    private readonly AsyncKeyStateMouse _fallback = new();
    private readonly Native.LowLevelProc _proc; // held so the GC never collects what native code calls
    private readonly object _lock = new();
    private readonly System.Threading.Timer _idle;
    private uint _threadId;
    private int _gen;
    private bool _running, _failed, _disposed;
    private long _lastAsk;

    public HookedMouse()
    {
        _proc = Proc;
        _idle = new System.Threading.Timer(_ => CheckIdle(), null, 1000, 1000);
    }

    public bool IsDown(InputKey button)
    {
        Volatile.Write(ref _lastAsk, Environment.TickCount64);
        EnsureHooked();
        return _state.IsDown(button) || _fallback.IsDown(button);
    }

    private void EnsureHooked()
    {
        if (Volatile.Read(ref _running)) return;
        lock (_lock)
        {
            if (_running || _failed || _disposed) return;
            _running = true;
            int gen = ++_gen;
            var t = new Thread(() => Pump(gen)) { IsBackground = true, Name = "CS2Chaos mouse hook", Priority = ThreadPriority.Highest };
            t.Start();
        }
    }

    private void CheckIdle()
    {
        lock (_lock)
        {
            if (!_running || Environment.TickCount64 - Volatile.Read(ref _lastAsk) < IdleAfter.TotalMilliseconds) return;
            Stop();
        }
    }

    private void Stop()
    {
        _running = false;
        _gen++;
        if (_threadId != 0) Native.PostThreadMessage(_threadId, Native.WM_QUIT, 0, 0);
        _threadId = 0;
        _state.Clear();
    }

    private void Pump(int gen)
    {
        Native.PeekMessage(out _, 0, 0, 0, Native.PM_NOREMOVE); // create the message queue before anyone posts to it
        var hook = Native.SetWindowsHookEx(WH_MOUSE_LL, _proc, Native.GetModuleHandle(null), 0);
        lock (_lock)
        {
            if (hook == 0) { if (gen == _gen) { _failed = true; _running = false; } return; }
            if (gen != _gen) { Native.UnhookWindowsHookEx(hook); return; } // stopped (and maybe restarted) while starting
            _threadId = Native.GetCurrentThreadId();
        }
        try { while (Native.GetMessage(out _, 0, 0, 0) > 0) { } }
        finally { Native.UnhookWindowsHookEx(hook); }
    }

    // Hot path for every mouse event on the machine: moves return at once; nothing may throw out of here.
    private unsafe nint Proc(int nCode, nint wParam, nint lParam)
    {
        try
        {
            if (nCode >= 0 && (int)wParam != WM_MOUSEMOVE)
            {
                var info = (MSLLHOOKSTRUCT*)lParam;
                _state.OnMessage((int)wParam, info->mouseData, info->dwExtraInfo == SendInputInjector.Tag);
            }
        }
        catch { /* pass the event through */ }
        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        _idle.Dispose();
        lock (_lock)
        {
            _disposed = true;
            if (_running) Stop();
        }
    }
}
