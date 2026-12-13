using NAudio.CoreAudioApi;

namespace CS2Chaos.Audio;

public static class AudioDevices
{
    /// <summary>Active render endpoints (id + friendly name). Empty if enumeration fails.</summary>
    public static IReadOnlyList<(string Id, string Name)> ListOutputs()
    {
        var list = new List<(string, string)>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            foreach (var d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (d) list.Add((d.ID, d.FriendlyName));
            }
        }
        catch (Exception) { }
        return list;
    }
}
