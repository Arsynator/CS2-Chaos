using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CS2Chaos.Effects;
using NAudio.CoreAudioApi;
using NAudio.MediaFoundation;
using NAudio.Wave;

namespace CS2Chaos.Media;

/// <summary>
/// Plays the streamer's own videos for Ad Break. Video is decoded with Windows' Media Foundation (the source reader
/// converts any codec Windows can play to RGB32), the sound plays through the fake-sound device at the fake-sound
/// volume. The newest frame is kept for the window over the game and the overlay's MJPEG stream, so both show exactly
/// the same picture. A paused ad (death, alt-tab) holds its frame and its sound.
/// </summary>
public sealed class AdPlayer : IAdPlayer, IDisposable
{
    public static readonly string[] Extensions = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" };

    private readonly Func<string> _folder;
    private readonly Func<string?> _deviceId;
    private readonly Func<float> _volume;
    private readonly Action<string> _warn;
    private readonly object _lock = new();
    private readonly Random _rng = new();

    private Session? _session;
    private int _serial;

    public AdPlayer(Func<string> folder, Func<string?> deviceId, Func<float> volume, Action<string> warn)
    {
        _folder = folder;
        _deviceId = deviceId;
        _volume = volume;
        _warn = warn;
    }

    public string Folder => _folder();

    public IReadOnlyList<string> Videos()
    {
        try
        {
            var dir = _folder();
            if (!Directory.Exists(dir)) return Array.Empty<string>();
            return Directory.EnumerateFiles(dir)
                .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Array.Empty<string>();
        }
    }

    public string? WhyUnavailable() => Videos().Count == 0 ? $"no videos in {_folder()}" : null;

    public bool Play()
    {
        var videos = Videos();
        if (videos.Count == 0) return false;
        string file;
        lock (_rng) file = videos[_rng.Next(videos.Count)];
        lock (_lock)
        {
            _session?.Dispose();
            _lastKeep = Environment.TickCount64;
            _session = new Session(file, ++_serial, _deviceId(), Math.Clamp(_volume(), 0f, 1f), _warn);
        }
        return true;
    }

    public void Pause() { lock (_lock) _session?.SetPaused(true); }
    public void Resume() { lock (_lock) { _lastKeep = Environment.TickCount64; _session?.SetPaused(false); } }

    /// <summary>An ad whose effect stopped calling <see cref="KeepAlive"/> for this long is stopped.</summary>
    public const int OrphanMs = 1500;
    private long _lastKeep;

    public void KeepAlive() { lock (_lock) _lastKeep = Environment.TickCount64; }

    public void Stop()
    {
        lock (_lock) StopLocked();
    }

    private void StopLocked()
    {
        _session?.Dispose();
        _session = null;
    }

    /// <summary>The current session, after dropping one whose effect is gone.</summary>
    private Session? Current()
    {
        if (_session is not null && Environment.TickCount64 - _lastKeep > OrphanMs) StopLocked();
        return _session;
    }

    public bool Ended { get { lock (_lock) return Current() is not { Ended: false }; } }

    public AdView? View()
    {
        lock (_lock) return Current() is { Ended: false, Paused: false } s ? s.View() : null;
    }

    /// <summary>Runs <paramref name="draw"/> with the newest frame (under the frame lock: keep it short). False when there is none.</summary>
    public bool WithFrame(Action<Bitmap, AdView> draw)
    {
        Session? s;
        lock (_lock) s = Current();
        return s is { Paused: false } && s.WithFrame(draw);
    }

    public void Dispose() => Stop();

    /// <summary>One video playing: a decode thread, the sound, and a clock that stops while paused.</summary>
    private sealed class Session : IDisposable
    {
        private readonly string _file;
        private readonly int _serial;
        private readonly Action<string> _warn;
        private readonly Stopwatch _clock = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly object _frameLock = new();
        private readonly Thread _thread;
        private Bitmap? _frame, _back;
        private int _frameNo;
        private volatile bool _ended, _paused;
        private double _duration;
        private AudioFileReader? _audio;
        private WasapiOut? _out;

        public Session(string file, int serial, string? deviceId, float volume, Action<string> warn)
        {
            _file = file;
            _serial = serial;
            _warn = warn;
            StartAudio(deviceId, volume);
            _clock.Start();
            _thread = new Thread(Decode) { IsBackground = true, Name = "Ad Break video" };
            _thread.Start();
        }

        public bool Ended => _ended;
        public bool Paused => _paused;

        public AdView View()
        {
            int n;
            lock (_frameLock) n = _frameNo;
            return new AdView(_serial, Path.GetFileNameWithoutExtension(_file), _clock.Elapsed.TotalSeconds, _duration, n);
        }

        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            if (paused) _clock.Stop(); else _clock.Start();
            try { if (paused) _out?.Pause(); else _out?.Play(); }
            catch (Exception) { /* sound is a bonus */ }
        }

        public bool WithFrame(Action<Bitmap, AdView> draw)
        {
            var view = View();
            lock (_frameLock)
            {
                if (_frame is null) return false;
                draw(_frame, view);
                return true;
            }
        }

        private void StartAudio(string? deviceId, float volume)
        {
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                MMDevice? device = null;
                if (!string.IsNullOrEmpty(deviceId))
                {
                    try { device = enumerator.GetDevice(deviceId); } catch (Exception) { device = null; }
                    if (device is { State: not DeviceState.Active }) device = null;
                }
                device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _audio = new AudioFileReader(_file) { Volume = volume };
                _duration = _audio.TotalTime.TotalSeconds;
                _out = new WasapiOut(device, AudioClientShareMode.Shared, false, 100);
                _out.Init(_audio);
                _out.Play();
            }
            catch (Exception)
            {
                // A video without sound (or a codec NAudio can't open): plays silently.
                try { _out?.Dispose(); } catch (Exception) { }
                try { _audio?.Dispose(); } catch (Exception) { }
                _out = null;
                _audio = null;
            }
        }

        private static readonly Guid EnableVideoProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
        private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        private static readonly Guid SubType = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        private static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
        private static readonly Guid Rgb32 = new("00000016-0000-0010-8000-00aa00389b71");
        private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
        private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
        private static readonly Guid PdDuration = new("6c990d33-bb8e-477a-8598-0d5d96fcd88a");
        private const int FirstVideo = unchecked((int)0xFFFFFFFC), AllStreams = unchecked((int)0xFFFFFFFE), MediaSource = -1;

        private void Decode()
        {
            IMFSourceReader? reader = null;
            try
            {
                MediaFoundationApi.Startup();
                var attrs = MediaFoundationApi.CreateAttributes(1);
                attrs.SetUINT32(EnableVideoProcessing, 1);
                MediaFoundationInterop.MFCreateSourceReaderFromURL(_file, attrs, out reader);
                Marshal.ReleaseComObject(attrs);
                reader.SetStreamSelection(AllStreams, false);
                reader.SetStreamSelection(FirstVideo, true);
                var want = MediaFoundationApi.CreateMediaType();
                want.SetGUID(MajorType, Video);
                want.SetGUID(SubType, Rgb32);
                reader.SetCurrentMediaType(FirstVideo, IntPtr.Zero, want);
                Marshal.ReleaseComObject(want);
                if (_duration <= 0) _duration = DurationOf(reader);
                var (w, h, stride) = Format(reader);

                while (!_cts.IsCancellationRequested)
                {
                    reader.ReadSample(FirstVideo, 0, out _, out var flags, out var time, out var sample);
                    if ((flags & MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) != 0) (w, h, stride) = Format(reader);
                    if (sample is null)
                    {
                        if ((flags & MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM) != 0) break;
                        continue;
                    }
                    try
                    {
                        // Wait for the frame's moment on the clock (which stands still while paused).
                        double at = (long)time / 1e7;
                        while (!_cts.IsCancellationRequested && _clock.Elapsed.TotalSeconds < at)
                            Thread.Sleep(Math.Clamp((int)((at - _clock.Elapsed.TotalSeconds) * 1000), 1, 20));
                        if (_cts.IsCancellationRequested) break;
                        if (_clock.Elapsed.TotalSeconds - at > 0.25) continue; // far behind: drop it
                        Publish(sample, w, h, stride);
                    }
                    finally { Marshal.ReleaseComObject(sample); }
                }
                // Let the sound finish if it is longer than the picture.
                while (!_cts.IsCancellationRequested && _clock.Elapsed.TotalSeconds < _duration) Thread.Sleep(50);
            }
            catch (Exception ex)
            {
                _warn($"Ad Break couldn't play {Path.GetFileName(_file)}: {ex.Message}");
            }
            finally
            {
                if (reader is not null) try { Marshal.ReleaseComObject(reader); } catch (Exception) { }
                _ended = true;
            }
        }

        private static (int W, int H, int Stride) Format(IMFSourceReader reader)
        {
            reader.GetCurrentMediaType(FirstVideo, out var type);
            try
            {
                type.GetUINT64(FrameSize, out var size);
                int w = (int)(size >> 32), h = (int)(size & 0xFFFFFFFF);
                int stride = w * 4;
                try { type.GetUINT32(DefaultStride, out var s); stride = s; } catch (COMException) { }
                return (w, h, stride);
            }
            finally { Marshal.ReleaseComObject(type); }
        }

        private static double DurationOf(IMFSourceReader reader)
        {
            var pv = Marshal.AllocHGlobal(24);
            try
            {
                for (int i = 0; i < 24; i++) Marshal.WriteByte(pv, i, 0);
                if (reader.GetPresentationAttribute(MediaSource, PdDuration, pv) != 0) return 0;
                return Marshal.ReadInt64(pv, 8) / 1e7; // PROPVARIANT VT_UI8: the value after the 8-byte header
            }
            catch (Exception) { return 0; }
            finally { Marshal.FreeHGlobal(pv); }
        }

        private void Publish(IMFSample sample, int w, int h, int stride)
        {
            if (w <= 0 || h <= 0) return;
            sample.ConvertToContiguousBuffer(out var buffer);
            try
            {
                buffer.Lock(out var data, out _, out var length);
                try
                {
                    if (_back is null || _back.Width != w || _back.Height != h)
                    {
                        _back?.Dispose();
                        _back = new Bitmap(w, h, PixelFormat.Format32bppRgb);
                    }
                    var bits = _back.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        int row = w * 4, abs = Math.Abs(stride);
                        if (abs * (h - 1) + row > length) return; // a buffer smaller than the format says: skip it
                        for (int y = 0; y < h; y++)
                        {
                            // A negative stride means bottom-up rows.
                            var src = stride >= 0 ? data + y * stride : data + (h - 1 - y) * abs;
                            unsafe { Buffer.MemoryCopy((void*)src, (void*)(bits.Scan0 + y * bits.Stride), bits.Stride, row); }
                        }
                    }
                    finally { _back.UnlockBits(bits); }
                }
                finally { buffer.Unlock(); }
            }
            finally { Marshal.ReleaseComObject(buffer); }
            lock (_frameLock)
            {
                (_frame, _back) = (_back, _frame);
                _frameNo++;
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _ended = true;
            if (Thread.CurrentThread != _thread) _thread.Join(1000);
            try { _out?.Stop(); _out?.Dispose(); } catch (Exception) { }
            try { _audio?.Dispose(); } catch (Exception) { }
            lock (_frameLock)
            {
                _frame?.Dispose();
                _frame = null;
            }
            _back?.Dispose();
            _back = null;
        }
    }
}
