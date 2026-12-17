using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>One Jellyfin library and its scan.</summary>
/// <param name="Id">The library's item id.</param>
/// <param name="Name">Library name.</param>
/// <param name="Scanning">Whether Jellyfin is scanning it or has it queued.</param>
/// <param name="Percent">Jellyfin's own progress, 0-100, when it reports one.</param>
/// <param name="Since">When the scan started (as far as the plugin saw it).</param>
/// <param name="CanAbort">Whether this scan can be aborted: only one started on the Downloads page, waiting or running.</param>
/// <param name="Queued">Whether it waits for the scans started before it.</param>
/// <param name="Aborting">Whether it was told to stop and has not stopped yet.</param>
/// <param name="Aborted">Whether the last scan from the Downloads page was aborted (not scanning now).</param>
/// <param name="FullScan">Whether it is scanned by Jellyfin's own scan of all libraries, which can only be stopped as a whole.</param>
public sealed record LibraryScan(Guid Id, string Name, bool Scanning, double? Percent, DateTimeOffset? Since, bool CanAbort = false, bool Queued = false, bool Aborting = false, bool Aborted = false, bool FullScan = false);

/// <summary>A library as Jellyfin reports it.</summary>
/// <param name="Id">Item id.</param>
/// <param name="Name">Name.</param>
/// <param name="Status">"Active", "Queued" or "Idle".</param>
/// <param name="Progress">Progress 0-100 while active.</param>
public sealed record LibraryState(Guid Id, string Name, string? Status, double? Progress);

/// <summary>
/// "Scan library" on the Downloads page: refreshes whole libraries the way Jellyfin's own "Scan library" does
/// (one refresh per library, so each reports its own percent in <c>/Library/VirtualFolders</c>). The refreshes run
/// here, one after the other (<see cref="ScanLine"/>), not in Jellyfin's refresh queue, so each can be aborted.
/// </summary>
public sealed class LibraryScans : IDisposable
{
    /// <summary>Key of Jellyfin's scheduled task "Scan media library".</summary>
    internal const string FullScanTask = "RefreshLibrary";

    private readonly ILibraryManager _library;
    private readonly IProviderManager _providers;
    private readonly IFileSystem _fileSystem;
    private readonly ITaskManager _tasks;
    private readonly ScanLine _queue;
    private readonly TimeProvider _time;
    private readonly ILogger<LibraryScans> _logger;
    private readonly Dictionary<Guid, DateTimeOffset> _since = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryScans"/> class.
    /// </summary>
    /// <param name="library">Library manager.</param>
    /// <param name="providers">Provider manager (refresh queue).</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="tasks">Jellyfin's scheduled tasks (its scan of all libraries).</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public LibraryScans(ILibraryManager library, IProviderManager providers, IFileSystem fileSystem, ITaskManager tasks, TimeProvider time, ILogger<LibraryScans> logger)
    {
        _tasks = tasks;
        _queue = new ScanLine(RunAsync, logger);
        _library = library;
        _providers = providers;
        _fileSystem = fileSystem;
        _time = time;
        _logger = logger;
    }

    /// <summary>Every library with its scan state.</summary>
    /// <returns>The libraries in Jellyfin's order.</returns>
    public IReadOnlyList<LibraryScan> Current()
    {
        var states = Read();
        foreach (var s in states.Where(s => IsScanning(s.Status) && _queue.State(s.Id) == OwnScan.None))
        {
            _queue.ForgetAborted(s.Id); // Jellyfin scans it now: how that ends is not "aborted"
        }

        lock (_lock)
        {
            return Project(states, _since, _time.GetUtcNow(), _queue.State, _queue.WasAborted, _library.IsScanRunning);
        }
    }

    /// <summary>Aborts the scan of one library when it was started here and still waits or runs; anything else is left alone.</summary>
    /// <param name="id">Library id.</param>
    /// <returns>The libraries afterwards.</returns>
    public IReadOnlyList<LibraryScan> Cancel(Guid id)
    {
        if (!_queue.Cancel(id))
        {
            return Current();
        }

        lock (_lock)
        {
            _since.Remove(id); // no "started a moment ago" for an aborted scan
        }

        var now = Current();
        _logger.LogInformation("Library scan of {Library} aborted from the Downloads page", now.FirstOrDefault(l => l.Id == id)?.Name);
        return now;
    }

    /// <summary>Stops Jellyfin's own scan of all libraries, as a whole (its scheduled task), when it runs.</summary>
    /// <returns>The libraries afterwards.</returns>
    public IReadOnlyList<LibraryScan> StopFullScan()
    {
        var task = _tasks.ScheduledTasks.FirstOrDefault(t => t.ScheduledTask.Key == FullScanTask);
        if (task is { State: TaskState.Running })
        {
            _tasks.Cancel(task);
            _logger.LogInformation("Jellyfin's scan of all libraries stopped from the Downloads page");
        }

        return Current();
    }

    /// <inheritdoc />
    public void Dispose() => _queue.Dispose();

    /// <summary>Starts a scan of one library, or of every library (<paramref name="id"/> null). A library already scanning is left alone.</summary>
    /// <param name="id">Library id, or null for all.</param>
    /// <returns>The libraries after starting.</returns>
    public IReadOnlyList<LibraryScan> Start(Guid? id)
    {
        var now = _time.GetUtcNow();
        foreach (var lib in Read().Where(l => id is null || l.Id == id))
        {
            if (IsScanning(lib.Status) || !_queue.Start(lib.Id))
            {
                continue;
            }

            lock (_lock)
            {
                _since[lib.Id] = now;
            }

            _logger.LogInformation("Library scan of {Library} started from the Downloads page", lib.Name);
        }

        return Current();
    }

    /// <summary>
    /// The scan state of each library. A library started here counts as scanning while it waits or runs here, also
    /// before Jellyfin reports it; its start time is forgotten once it is idle again.
    /// </summary>
    /// <param name="states">Libraries as Jellyfin reports them.</param>
    /// <param name="since">Start times, updated in place.</param>
    /// <param name="now">Now.</param>
    /// <returns>The scans.</returns>
    /// <param name="own">Where the scan started here stands, per library (none: nothing started here).</param>
    /// <param name="aborted">Whether the last scan from here was aborted, per library.</param>
    /// <param name="fullScan">Whether Jellyfin's own scan of all libraries runs.</param>
    internal static IReadOnlyList<LibraryScan> Project(IReadOnlyList<LibraryState> states, IDictionary<Guid, DateTimeOffset> since, DateTimeOffset now, Func<Guid, OwnScan>? own = null, Func<Guid, bool>? aborted = null, bool fullScan = false)
    {
        var result = new List<LibraryScan>();
        foreach (var s in states)
        {
            var mine = own?.Invoke(s.Id) ?? OwnScan.None;
            var busy = IsScanning(s.Status) || mine != OwnScan.None;
            if (busy)
            {
                since.TryAdd(s.Id, now);
            }
            else
            {
                since.Remove(s.Id);
            }

            result.Add(new LibraryScan(s.Id, s.Name, busy, busy ? s.Progress : null, busy && since.TryGetValue(s.Id, out var at) ? at : null,
                CanAbort: mine is OwnScan.Queued or OwnScan.Running,
                Queued: mine == OwnScan.Queued,
                Aborting: mine == OwnScan.Aborting,
                Aborted: !busy && aborted?.Invoke(s.Id) == true,
                FullScan: busy && mine == OwnScan.None && fullScan));
        }

        return result;
    }

    private static bool IsScanning(string? status) => status is "Active" or "Queued";

    // What Jellyfin's refresh queue does for one library (ProviderManager.RefreshFullItem), but with this scan's own token.
    private async Task RunAsync(Guid id, CancellationToken cancellationToken)
    {
        if (_library.GetItemById(id) is not { } item)
        {
            return;
        }

        var options = new MetadataRefreshOptions(new DirectoryService(_fileSystem))
        {
            MetadataRefreshMode = MetadataRefreshMode.Default,
            ImageRefreshMode = MetadataRefreshMode.Default,
            ReplaceAllMetadata = false,
            ReplaceAllImages = false,
        };
        _library.ClearIgnoreRuleCache();
        try
        {
            await _providers.RefreshFullItem(item, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _library.ClearIgnoreRuleCache();
        }
    }

    private List<LibraryState> Read() => _library.GetVirtualFolders(true)
        .Where(v => Guid.TryParse(v.ItemId, out _))
        .Select(v => new LibraryState(Guid.Parse(v.ItemId), v.Name, v.RefreshStatus, v.RefreshProgress))
        .ToList();
}
