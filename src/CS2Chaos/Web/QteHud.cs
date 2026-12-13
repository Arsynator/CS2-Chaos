using CS2Chaos.Effects;

namespace CS2Chaos.Web;

/// <summary>The quick-time event on screen now (one at a time), for the overlay and the window over the game.</summary>
public sealed class QteHud : IQteHud
{
    private readonly object _lock = new();
    private QteView? _view;

    public void Show(QteView view)
    {
        lock (_lock) _view = view;
    }

    public void Clear(string id)
    {
        lock (_lock)
        {
            if (_view?.Id == id) _view = null;
        }
    }

    public QteView? Snapshot()
    {
        lock (_lock) return _view;
    }
}
