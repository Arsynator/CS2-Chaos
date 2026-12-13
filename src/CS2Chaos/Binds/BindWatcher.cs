namespace CS2Chaos.Binds;

/// <summary>
/// Watches the CS2 bind file. Keeps the last good map on parse errors.
/// <see cref="Changed"/> fires after every reload attempt (success or failure) with <see cref="Current"/>;
/// check <see cref="LastError"/> to tell them apart.
/// </summary>
public sealed class BindWatcher : IDisposable
{
    private readonly string _path;
    private readonly FileSystemWatcher? _fsw;
    private readonly System.Threading.Timer _debounce;
    private readonly object _gate = new();
    private volatile BindMap _current = BindMap.Empty;
    private volatile string? _lastError;
    private bool _disposed;

    public BindMap Current => _current;
    public string? LastError => _lastError;
    public event Action<BindMap>? Changed;

    public BindWatcher(string path)
    {
        _path = Path.GetFullPath(path);
        _debounce = new System.Threading.Timer(_ => Reload(), null, Timeout.Infinite, Timeout.Infinite);
        Reload(raise: false);

        var dir = Path.GetDirectoryName(_path);
        if (dir is not null && Directory.Exists(dir))
        {
            _fsw = new FileSystemWatcher(dir, Path.GetFileName(_path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime,
            };
            _fsw.Changed += OnFsEvent;
            _fsw.Created += OnFsEvent;
            _fsw.Renamed += OnFsEvent;
            _fsw.EnableRaisingEvents = true;
        }
    }

    private void OnFsEvent(object? sender, FileSystemEventArgs e)
    {
        lock (_gate)
        {
            if (!_disposed) _debounce.Change(300, Timeout.Infinite);
        }
    }

    private void Reload(bool raise = true)
    {
        lock (_gate) { if (_disposed) return; }
        try
        {
            var text = ReadWithRetry();
            _current = BindMap.FromBindings(VcfgParser.ParseBindings(text));
            _lastError = null;
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
        }
        if (raise) Changed?.Invoke(_current);
    }

    private string ReadWithRetry()
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs);
                return sr.ReadToEnd();
            }
            catch (IOException) when (attempt < 3)
            {
                Thread.Sleep(100);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        _fsw?.Dispose();
        _debounce.Dispose();
    }
}
