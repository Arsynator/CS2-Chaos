using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CS2Chaos.Audio;

/// <summary>
/// Plays the streamer's fake game sounds on a chosen output device. <see cref="Play"/> returns immediately;
/// decoding and playback happen on a background task. Overlapping plays are allowed.
/// </summary>
public sealed class SoundPlayer : ISoundPlayer
{
    private readonly string _dir;
    private readonly Func<string?> _deviceId;
    private readonly Func<float> _volume;
    private readonly Random _rng = new();
    private volatile string? _lastWarning;

    public SoundPlayer(string soundsDir, Func<string?> deviceId, Func<float> volume)
    {
        _dir = soundsDir;
        _deviceId = deviceId;
        _volume = volume;
    }

    public string? LastWarning => _lastWarning;

    public bool HasSounds(string effectId) => FilesFor(effectId).Count > 0;

    /// <summary>Files named <c>&lt;id&gt;</c>, <c>&lt;id&gt;2</c>, <c>&lt;id&gt;_2</c> or <c>&lt;id&gt;-2</c> with a .wav/.mp3 extension.</summary>
    public IReadOnlyList<string> FilesFor(string effectId)
    {
        try
        {
            if (!Directory.Exists(_dir)) return Array.Empty<string>();
            var result = new List<string>();
            foreach (var path in Directory.EnumerateFiles(_dir))
            {
                var ext = Path.GetExtension(path);
                if (!ext.Equals(".wav", StringComparison.OrdinalIgnoreCase) &&
                    !ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)) continue;
                if (StemMatches(Path.GetFileNameWithoutExtension(path), effectId)) result.Add(path);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    private static bool StemMatches(string stem, string id)
    {
        if (!stem.StartsWith(id, StringComparison.OrdinalIgnoreCase)) return false;
        if (stem.Length == id.Length) return true;
        var c = stem[id.Length];
        if (char.IsAsciiDigit(c)) return true;
        return (c == '_' || c == '-') && stem.Length > id.Length + 1 && char.IsAsciiDigit(stem[id.Length + 1]);
    }

    public void Play(string effectId)
    {
        var files = FilesFor(effectId);
        if (files.Count == 0) return;
        string file;
        lock (_rng) file = files[_rng.Next(files.Count)];
        var id = _deviceId();
        var volume = Math.Clamp(_volume(), 0f, 1f);
        Task.Run(() => PlayFile(file, id, volume));
    }

    private void PlayFile(string file, string? deviceId, float volume)
    {
        AudioFileReader? reader = null;
        WasapiOut? output = null;
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDevice? device = null;
            if (!string.IsNullOrEmpty(deviceId))
            {
                try { device = enumerator.GetDevice(deviceId); }
                catch (Exception) { device = null; }
                if (device is { State: not DeviceState.Active }) device = null;
                if (device is null) _lastWarning = "Selected output device not found; using the default device.";
            }
            device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

            reader = new AudioFileReader(file) { Volume = volume };
            output = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
            var r = reader;
            var o = output;
            // Runs on an NAudio thread: an exception escaping here would crash the process.
            o.PlaybackStopped += (_, _) =>
            {
                try { o.Dispose(); } catch (Exception) { }
                try { r.Dispose(); } catch (Exception) { }
            };
            output.Init(reader);
            output.Play();
        }
        catch (Exception ex)
        {
            _lastWarning = $"Sound playback failed: {ex.Message}";
            try { output?.Dispose(); } catch (Exception) { }
            try { reader?.Dispose(); } catch (Exception) { }
        }
    }
}
