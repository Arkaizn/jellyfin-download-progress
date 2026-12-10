using System.Collections.Concurrent;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Who has a progress view open: each poll is a heartbeat, valid for a few seconds.</summary>
public sealed class ViewerRegistry
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _seen = new();
    private readonly TimeProvider _time;

    /// <summary>
    /// Initializes a new instance of the <see cref="ViewerRegistry"/> class.
    /// </summary>
    /// <param name="time">Clock.</param>
    public ViewerRegistry(TimeProvider time) => _time = time;

    /// <summary>Raised when the first viewer arrives (the poller speeds up at once).</summary>
    public event EventHandler? FirstViewer;

    /// <summary>Records a heartbeat.</summary>
    /// <param name="userId">User.</param>
    public void Touch(Guid userId)
    {
        var had = HasViewers;
        _seen[userId] = _time.GetUtcNow();
        if (!had)
        {
            FirstViewer?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets a value indicating whether anyone is watching.</summary>
    public bool HasViewers
    {
        get
        {
            var cutoff = _time.GetUtcNow() - Lifetime;
            foreach (var (user, at) in _seen)
            {
                if (at >= cutoff)
                {
                    return true;
                }

                _seen.TryRemove(user, out _);
            }

            return false;
        }
    }
}
