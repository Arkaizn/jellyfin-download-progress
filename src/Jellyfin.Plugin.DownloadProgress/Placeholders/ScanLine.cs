using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Where a library scan started on the Downloads page stands.</summary>
public enum OwnScan
{
    /// <summary>Not started here, or over.</summary>
    None,

    /// <summary>Waits for the scans before it.</summary>
    Queued,

    /// <summary>Runs.</summary>
    Running,

    /// <summary>Runs, and was told to stop.</summary>
    Aborting,
}

/// <summary>
/// The library scans started on the Downloads page: one at a time, in the order they were started, each with its
/// own cancellation, so a single scan can be aborted (Jellyfin's own refresh queue cannot do that).
/// </summary>
public sealed class ScanLine : IDisposable
{
    private readonly Func<Guid, CancellationToken, Task> _run;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private readonly List<Guid> _queued = [];
    private readonly HashSet<Guid> _aborted = [];
    private readonly CancellationTokenSource _stop = new();
    private CancellationTokenSource? _current;
    private Guid _running;
    private bool _aborting;
    private bool _working;
    private bool _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ScanLine"/> class.
    /// </summary>
    /// <param name="run">Scans one library until done or cancelled.</param>
    /// <param name="logger">Logger.</param>
    public ScanLine(Func<Guid, CancellationToken, Task> run, ILogger logger)
    {
        _run = run;
        _logger = logger;
    }

    /// <summary>Gets the task of the worker while scans run or wait (tests wait for it).</summary>
    internal Task Idle { get; private set; } = Task.CompletedTask;

    /// <summary>Adds a library to the end of the queue. One that already waits or runs is left alone.</summary>
    /// <param name="id">Library id.</param>
    /// <returns>False when it already waits or runs.</returns>
    public bool Start(Guid id)
    {
        lock (_lock)
        {
            if (_disposed || _queued.Contains(id) || (_current is not null && _running == id))
            {
                return false;
            }

            _aborted.Remove(id);
            _queued.Add(id);
            if (!_working)
            {
                _working = true;
                Idle = Task.Run(WorkAsync);
            }

            return true;
        }
    }

    /// <summary>Aborts a library's scan: a waiting one is taken out, a running one is cancelled. Anything else is left alone.</summary>
    /// <param name="id">Library id.</param>
    /// <returns>True when there was a scan to abort.</returns>
    public bool Cancel(Guid id)
    {
        CancellationTokenSource running;
        lock (_lock)
        {
            if (_queued.Remove(id))
            {
                _aborted.Add(id);
                return true;
            }

            if (_current is null || _running != id || _aborting)
            {
                return false; // just finished, already told, or never started here: nothing to do
            }

            _aborting = true;
            running = _current;
        }

        try
        {
            running.Cancel(); // outside the lock: what listens to the token runs right here
        }
        catch (ObjectDisposedException)
        {
            // it ended in this very moment
        }

        return true;
    }

    /// <summary>Forgets that a library's last scan from here was aborted (something else scans it now).</summary>
    /// <param name="id">Library id.</param>
    public void ForgetAborted(Guid id)
    {
        lock (_lock)
        {
            _aborted.Remove(id);
        }
    }

    /// <summary>Where a library's scan stands.</summary>
    /// <param name="id">Library id.</param>
    /// <returns>The state.</returns>
    public OwnScan State(Guid id)
    {
        lock (_lock)
        {
            return _current is not null && _running == id ? (_aborting ? OwnScan.Aborting : OwnScan.Running)
                : _queued.Contains(id) ? OwnScan.Queued : OwnScan.None;
        }
    }

    /// <summary>Whether the library's last scan from here was aborted (until it is started again).</summary>
    /// <param name="id">Library id.</param>
    /// <returns>True when aborted.</returns>
    public bool WasAborted(Guid id)
    {
        lock (_lock)
        {
            return _aborted.Contains(id);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _queued.Clear();
        }

        _stop.Cancel(); // the running scan ends through its linked token
    }

    private async Task WorkAsync()
    {
        while (true)
        {
            Guid id;
            CancellationTokenSource cts;
            lock (_lock)
            {
                if (_disposed || _queued.Count == 0)
                {
                    _working = false;
                    return;
                }

                id = _queued[0];
                _queued.RemoveAt(0);
                cts = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                (_running, _current) = (id, cts);
            }

            var cancelled = false;
            try
            {
                await _run(id, cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                cancelled = true; // aborted, or the server shuts down: not an error
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Library scan failed");
            }

            lock (_lock)
            {
                if (cancelled && _aborting)
                {
                    _aborted.Add(id); // a scan that ended by itself just before the abort stays "done"
                }

                _current = null;
                _aborting = false;
            }

            cts.Dispose();
        }
    }
}
