using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace CS2Chaos.Audio;

/// <summary>Mutes CS2's own audio sessions ("Deaf") and restores each session's previous mute state. Never throws.</summary>
public sealed class Cs2SessionMute : IGameMute
{
    private readonly object _lock = new();
    // Key: device id + session instance id. Value: the mute state before we touched it.
    private readonly Dictionary<string, bool> _previous = new();

    public void Mute()
    {
        lock (_lock)
        {
            ForEachCs2Session((key, volume) =>
            {
                // Idempotent: keep the first remembered value so a second Mute doesn't record our own mute.
                if (_previous.TryAdd(key, volume.Mute)) volume.Mute = true;
                else if (!volume.Mute) volume.Mute = true;
            });
        }
    }

    public void Unmute()
    {
        lock (_lock)
        {
            if (_previous.Count == 0) return;
            // Only entries actually restored are forgotten. One whose restore threw (or that could not be
            // reached because enumeration failed) is kept, so a later Unmute (panic, exit) retries it.
            // A leftover entry for a closed CS2 session is harmless: session instance ids are not reused.
            var restored = new List<string>();
            ForEachCs2Session((key, volume) =>
            {
                if (!_previous.TryGetValue(key, out var was)) return;
                volume.Mute = was; // throws -> caught per session in ForEachCs2Session, entry kept
                restored.Add(key);
            });
            foreach (var k in restored) _previous.Remove(k);
        }
    }

    private static void ForEachCs2Session(Action<string, SimpleAudioVolume> action)
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    try
                    {
                        var sessions = device.AudioSessionManager.Sessions;
                        for (int i = 0; i < sessions.Count; i++)
                        {
                            try
                            {
                                var s = sessions[i];
                                if (!IsCs2((int)s.GetProcessID)) continue;
                                action(device.ID + "|" + s.GetSessionInstanceIdentifier, s.SimpleAudioVolume);
                            }
                            catch (Exception) { }
                        }
                    }
                    catch (Exception) { }
                }
            }
        }
        catch (Exception) { }
    }

    private static bool IsCs2(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName.Equals("cs2", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }
}
