using System.ComponentModel;
using System.Runtime.InteropServices;
using CS2Chaos.Binds;

namespace CS2Chaos.Input;

/// <summary>
/// Global low-level keyboard hook on a dedicated message-pump thread. Each key event is run through the
/// <see cref="InputFilter"/>; blocked events are swallowed and the panic chord raises <see cref="PanicPressed"/>.
/// There is deliberately no mouse hook: CS2 reads the mouse through raw input, below the hook, so swallowing or
/// transforming mouse input there has no effect (mouse buttons are blocked by unbinding them through the console).
/// Watching which mouse buttons are held is <see cref="HookedMouse"/>'s job, installed only while needed.
/// The callback is on the hot path for every key on the machine: no I/O, no logging, no per-event
/// allocation, no SendInput (Windows silently removes a hook whose callback is too slow).
/// </summary>
public sealed class InputHooks : IDisposable
{
    private readonly InputFilter _filter;

    // Held in fields so the GC never collects the delegates native code is calling.
    private readonly Native.LowLevelProc _keyboardProc;
    private readonly WaitCallback _raisePanic, _raiseShield;

    private Thread? _thread;
    private uint _threadId;
    private nint _keyboardHook;
    private volatile bool _active;
    private int _disposed;

    public InputHooks(InputFilter filter)
    {
        _filter = filter;
        _keyboardProc = KeyboardProc;
        _raisePanic = _ => PanicPressed?.Invoke();
        _raiseShield = _ => ShieldPressed?.Invoke();
    }

    /// <summary>Raised on a thread-pool thread when the panic chord is pressed.</summary>
    public event Action? PanicPressed;

    /// <summary>The Streamer's Shield chord was pressed (raised on the thread pool).</summary>
    public event Action? ShieldPressed;

    public bool Active => _active;

    /// <summary>Installs the hook on a new thread. Throws <see cref="Win32Exception"/> if installation fails.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);
        if (_thread != null) throw new InvalidOperationException("Hooks already started.");

        int error = 0;
        using var ready = new ManualResetEventSlim();
        // Highest priority: Windows silently removes a low-level hook whose callback is late, and the
        // callbacks must win against a busy game for the CPU.
        _thread = new Thread(() => Pump(ready, ref error))
        {
            IsBackground = true,
            Name = "CS2Chaos input hooks",
            Priority = ThreadPriority.Highest,
        };
        _thread.Start();
        ready.Wait();

        if (error != 0)
        {
            _thread.Join();
            _thread = null;
            throw new Win32Exception(error, "Could not install the low-level keyboard hook.");
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        var t = _thread;
        if (t == null) return;
        Native.PostThreadMessage(_threadId, Native.WM_QUIT, 0, 0);
        t.Join(TimeSpan.FromSeconds(2));
    }

    private void Pump(ManualResetEventSlim ready, ref int error)
    {
        _threadId = Native.GetCurrentThreadId();
        Native.PeekMessage(out _, 0, 0, 0, Native.PM_NOREMOVE); // create the message queue before anyone posts to it

        var hMod = Native.GetModuleHandle(null);
        _keyboardHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
        if (_keyboardHook == 0) error = Marshal.GetLastWin32Error();

        if (error != 0)
        {
            Unhook();
            ready.Set();
            return;
        }

        _active = true;
        ready.Set();
        try
        {
            while (Native.GetMessage(out _, 0, 0, 0) > 0) { }
        }
        finally
        {
            _active = false;
            Unhook();
        }
    }

    private void Unhook()
    {
        if (_keyboardHook != 0) { Native.UnhookWindowsHookEx(_keyboardHook); _keyboardHook = 0; }
    }

    // The callback is guarded: an exception escaping a reverse P/Invoke callback fail-fasts the process,
    // which would leave injected keys stuck down. On any error the event simply passes through.
    private nint KeyboardProc(int nCode, nint wParam, nint lParam)
    {
        try
        {
            if (nCode >= 0 && HandleKeyboard(lParam)) return 1;
        }
        catch { /* pass the event through */ }
        return Native.CallNextHookEx(0, nCode, wParam, lParam);
    }

    /// <summary>True = swallow the event.</summary>
    private unsafe bool HandleKeyboard(nint lParam)
    {
        var info = (Native.KBDLLHOOKSTRUCT*)lParam;
        int code = (int)(info->scanCode & 0xFF);
        if ((info->flags & Native.LLKHF_EXTENDED) != 0) code |= 0xE000;
        bool down = (info->flags & Native.LLKHF_UP) == 0;
        bool injected = info->dwExtraInfo == SendInputInjector.Tag;
        return Apply(_filter.OnInput(InputKey.Scan(code), down, injected, (int)info->vkCode));
    }

    private bool Apply(KeyVerdict verdict)
    {
        switch (verdict)
        {
            case KeyVerdict.Block:
                return true;
            case KeyVerdict.Panic:
                ThreadPool.UnsafeQueueUserWorkItem(_raisePanic, null);
                return true;
            case KeyVerdict.Shield:
                ThreadPool.UnsafeQueueUserWorkItem(_raiseShield, null);
                return true;
            default:
                return false;
        }
    }
}
