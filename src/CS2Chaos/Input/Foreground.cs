using System.Collections.Concurrent;
using System.Diagnostics;

namespace CS2Chaos.Input;

/// <summary>Is CS2 the foreground window? Process names are cached per pid (looking one up is slow).</summary>
public static class Foreground
{
    // Entries expire so a reused pid (e.g. CS2 restarted) is looked up again.
    private const long CacheMs = 30_000;
    private static readonly ConcurrentDictionary<uint, (string Name, long Expires)> Names = new();

    public static bool IsCs2Foreground()
    {
        var hwnd = Native.GetForegroundWindow();
        if (hwnd == 0) return false;
        Native.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return false;

        var now = Environment.TickCount64;
        if (!Names.TryGetValue(pid, out var entry) || entry.Expires < now)
        {
            string name;
            try
            {
                using var p = Process.GetProcessById((int)pid);
                name = p.ProcessName;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException)
            {
                return false; // process already gone
            }
            if (Names.Count > 64) Names.Clear();
            Names[pid] = entry = (name, now + CacheMs);
        }
        return string.Equals(entry.Name, "cs2", StringComparison.OrdinalIgnoreCase);
    }
}
