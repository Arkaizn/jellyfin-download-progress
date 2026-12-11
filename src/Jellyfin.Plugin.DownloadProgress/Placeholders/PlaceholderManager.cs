using System.Collections.Concurrent;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Controller.Library;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>
/// Creates and removes placeholders after each reconcile, and refreshes only the affected folders. Runs on its
/// own worker so the tracking loop never waits for disk or library work.
/// </summary>
public sealed class PlaceholderManager : IHostedService, IDisposable
{
    private static readonly TimeSpan ScanCheckEvery = TimeSpan.FromSeconds(30);

    private readonly TrackingService _tracking;
    private readonly PlaceholderWriter _writer;
    private readonly TargetedRefresh _refresh;
    private readonly ILibraryManager _library;
    private readonly IConfigProvider _config;
    private readonly TimeProvider _time;
    private readonly ILogger<PlaceholderManager> _logger;
    private readonly SemaphoreSlim _signal = new(0);
    private readonly SemaphoreSlim _apply = new(1, 1); // the worker's apply and "remove all" never overlap
    private readonly ImportScans _scans;
    private IReadOnlyList<ScanTarget> _scanTargets = [];
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _problems = new(StringComparer.Ordinal);
    private readonly PlaceholderMarker _marker;
    private ReconcileResult? _latest;
    private bool _startupCleanupDone;
    private readonly HashSet<string> _idsChecked = new(StringComparer.Ordinal);

    // Written but possibly not yet in the tracking result this pass works from: not written twice.
    private readonly Dictionary<string, string> _written = new(StringComparer.Ordinal);
    private CancellationTokenSource? _stop;
    private Task? _worker;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaceholderManager"/> class.
    /// </summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="writer">Writer.</param>
    /// <param name="refresh">Targeted refresh.</param>
    /// <param name="library">Library manager.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="marker">Marker.</param>
    /// <param name="scans">Scans of imported titles.</param>
    public PlaceholderManager(TrackingService tracking, PlaceholderWriter writer, TargetedRefresh refresh, ILibraryManager library,
        IConfigProvider config, TimeProvider time, ILogger<PlaceholderManager> logger, PlaceholderMarker marker, ImportScans scans)
    {
        _scans = scans;
        _marker = marker;
        _tracking = tracking;
        _writer = writer;
        _refresh = refresh;
        _library = library;
        _config = config;
        _time = time;
        _logger = logger;
    }

    /// <summary>Gets folders that held files the plugin did not write (shown to admins).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Problems => _problems;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _tracking.Reconciled += OnReconciled;
        _library.ItemAdded += OnItemAdded;
        Plugin.UninstallCleanup = ct => RemoveAllAsync(ct);
        _stop = new CancellationTokenSource();
        _worker = Task.Run(() => WorkAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _tracking.Reconciled -= OnReconciled;
        _library.ItemAdded -= OnItemAdded;
        Plugin.UninstallCleanup = null;
        if (_stop is not null && _worker is not null)
        {
            await _stop.CancelAsync().ConfigureAwait(false);
            try
            {
                await _worker.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop?.Dispose();
        _signal.Dispose();
        _apply.Dispose();
    }

    /// <summary>Whether a folder is one of the paths of a Jellyfin library.</summary>
    /// <param name="folder">Folder.</param>
    /// <returns>True when registered.</returns>
    public bool IsRegistered(string folder)
    {
        var f = Path.TrimEndingDirectorySeparator(folder);
        return _library.GetVirtualFolders().Any(v => v.Locations.Any(l => Path.TrimEndingDirectorySeparator(l) == f));
    }

    /// <summary>Removes a placeholder now (cleanup task and orphans).</summary>
    /// <param name="root">Placeholder root.</param>
    /// <param name="folder">Folder.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Whether it is gone.</returns>
    public async Task<bool> RemoveAsync(string root, string folder, CancellationToken cancellationToken)
    {
        var result = _writer.Delete(root, folder);
        if (result.Unknown.Count > 0)
        {
            _problems[folder] = result.Unknown;
        }
        else
        {
            _problems.TryRemove(folder, out _);
        }

        if (result.Deleted)
        {
            // A season delete can take its series folder along: refresh the nearest folder that still exists.
            var parent = Path.GetDirectoryName(folder);
            while (parent is not null && !Directory.Exists(parent))
            {
                parent = Path.GetDirectoryName(parent);
            }

            if (parent is not null)
            {
                await _refresh.RefreshAsync(parent, cancellationToken).ConfigureAwait(false);
            }
        }

        return result.Deleted;
    }

    /// <summary>
    /// Removes every verified placeholder nothing needs any more, including ones the plugin lost track of. Only
    /// after a full read that reached every service, so an outage never looks like "declined".
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Number removed, or -1 when skipped.</returns>
    public async Task<int> CleanupAsync(CancellationToken cancellationToken)
    {
        var root = _config.Current.PlaceholderRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return 0;
        }

        if (!_tracking.LastFullReadComplete)
        {
            _logger.LogInformation("Placeholder cleanup skipped: not every service answered in the last read");
            return -1;
        }

        var keep = _tracking.KnownPlaceholders()
            .Concat(_tracking.Current.Items.Where(i => i.PlaceholderPath is not null).Select(i => i.PlaceholderPath!))
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.Ordinal);
        var removed = 0;
        foreach (var folder in CleanupTask.Candidates(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (keep.Contains(Path.GetFullPath(folder)) || _marker.Verify(root, folder) is null)
            {
                continue;
            }

            if (await RemoveAsync(root, folder, cancellationToken).ConfigureAwait(false))
            {
                removed++;
            }
        }

        _logger.LogInformation("Placeholder cleanup: {Count} removed", removed);
        return removed;
    }

    /// <summary>
    /// Before uninstalling (spec: documented cleanup): deletes every placeholder whose marker verifies, then takes
    /// the placeholder folders out of every library, so no new placeholder is written. Folders with files the plugin
    /// did not write stay and are reported. "Add placeholder folder" in the settings turns placeholders on again.
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Library paths taken out, placeholders removed, and folders left because of unknown files.</returns>
    public async Task<(int Paths, int Removed, IReadOnlyList<string> Left)> RemoveAllAsync(CancellationToken cancellationToken)
    {
        await _apply.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await RemoveAllCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _apply.Release();
        }
    }

    private async Task<(int Paths, int Removed, IReadOnlyList<string> Left)> RemoveAllCoreAsync(CancellationToken cancellationToken)
    {
        var root = _config.Current.PlaceholderRoot;
        if (string.IsNullOrEmpty(root))
        {
            return (0, 0, []);
        }

        // Placeholders first, while their paths still belong to the libraries, so the targeted refreshes drop
        // their items; the memory keeps their paths meanwhile, so none is written again.
        var removed = 0;
        var left = new List<string>();
        if (Directory.Exists(root))
        {
            foreach (var folder in CleanupTask.Candidates(root).ToList())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_marker.Verify(root, folder) is null)
                {
                    continue;
                }

                if (await RemoveAsync(root, folder, cancellationToken).ConfigureAwait(false))
                {
                    removed++;
                }
                else
                {
                    left.Add(folder); // its own files are gone: refresh it so its item leaves Jellyfin too
                    await _refresh.RefreshAsync(folder, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var paths = 0;
        foreach (var v in _library.GetVirtualFolders())
        {
            foreach (var location in v.Locations.Where(l => LibraryIndex.IsUnder(l, full)).ToList())
            {
                _library.RemoveMediaPath(v.Name, location);
                paths++;
            }
        }

        if (paths > 0)
        {
            await _refresh.SyncLibraryPathsAsync(cancellationToken).ConfigureAwait(false);
        }

        _tracking.ForgetPlaceholders();
        _written.Clear();
        _logger.LogInformation("All placeholders removed: {Paths} library paths, {Removed} placeholders, {Left} left with unknown files", paths, removed, left.Count);
        return (paths, removed, left);
    }

    // The placeholder's items as Jellyfin knows them: the film, or the series and the season.
    private List<Guid> PlaceholderItemIds(string folder, bool isMovie)
    {
        var ids = new List<Guid>();
        if (!Directory.Exists(folder))
        {
            return ids;
        }

        if (isMovie)
        {
            var file = Directory.EnumerateFiles(folder, "*.mp4").FirstOrDefault();
            if (file is not null && _library.FindByPath(file, isFolder: false) is { } film)
            {
                ids.Add(film.Id);
            }
        }
        else
        {
            foreach (var path in new[] { Path.GetDirectoryName(folder)!, folder })
            {
                if (_library.FindByPath(path, isFolder: true) is { } f)
                {
                    ids.Add(f.Id);
                }
            }
        }

        return ids;
    }

    private void OnReconciled(object? sender, ReconcileResult e)
    {
        Volatile.Write(ref _latest, e);
        if (_signal.CurrentCount == 0)
        {
            _signal.Release();
        }
    }

    private void OnItemAdded(object? sender, ItemChangeEventArgs e)
    {
        // A real title may have appeared: look again soon if anything waits for Jellyfin.
        if (Cadence.AwaitingJellyfin(_tracking.Current.Items))
        {
            _tracking.RequestFullRead();
        }
    }

    private async Task WorkAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                // Without news, it still wakes up now and then for scans that come due.
                if (!await _signal.WaitAsync(ScanCheckEvery, ct).ConfigureAwait(false))
                {
                    if (_scanTargets.Count > 0)
                    {
                        await _scans.RunDueAsync(_scanTargets, ct).ConfigureAwait(false);
                    }

                    continue;
                }

                var result = Volatile.Read(ref _latest);
                if (result is not null)
                {
                    await _apply.WaitAsync(ct).ConfigureAwait(false);
                    try
                    {
                        await ApplyAsync(result, ct).ConfigureAwait(false);
                    }
                    finally
                    {
                        _apply.Release();
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Placeholder update failed");
            }
        }
    }

    private async Task ApplyAsync(ReconcileResult result, CancellationToken ct)
    {
        var config = _config.Current;
        var root = config.PlaceholderRoot;
        var now = _time.GetUtcNow();
        var folders = _library.GetVirtualFolders().SelectMany(v => v.Locations).ToList();
        var plan = PlaceholderPlanner.Plan(result, config, IsRegistered, now, folders);

        foreach (var (key, folder) in plan.Delete)
        {
            if (string.IsNullOrEmpty(root))
            {
                break;
            }

            if (await RemoveAsync(root, folder, ct).ConfigureAwait(false))
            {
                _tracking.UpdateMemory(key, m => { m.PlaceholderPath = null; m.PlaceholderItemIds = []; }, readAgain: false);
                _written.Remove(key);
                _logger.LogInformation("Placeholder removed for {Key}", key);
            }
        }

        foreach (var key in _written.Keys.Where(k => result.Items.Any(i => i.Key == k && i.PlaceholderPath is not null)
                     || result.Items.All(i => i.Key != k)).ToList())
        {
            _written.Remove(key);
        }

        foreach (var (item, libraryFolder) in plan.Create)
        {
            if (_written.TryGetValue(item.Key, out var done) && Directory.Exists(done))
            {
                continue;
            }

            var folder = await _writer.WriteAsync(root, libraryFolder, item, ct).ConfigureAwait(false);
            if (folder is null)
            {
                continue;
            }

            await _refresh.RefreshAsync(folder, ct).ConfigureAwait(false);
            var ids = PlaceholderItemIds(folder, item.IsMovie);
            _tracking.UpdateMemory(item.Key, m => { m.PlaceholderPath = folder; m.PlaceholderItemIds = ids; }, readAgain: false);
            _written[item.Key] = folder;
            _logger.LogInformation("Placeholder created for {Key}", item.Key);
        }

        _scanTargets = plan.RefreshReal;
        await _scans.RunDueAsync(plan.RefreshReal, ct).ConfigureAwait(false);

        // Placeholders written before item ids were recorded (or before a restart wiped the library's ids) get them now.
        foreach (var item in result.Items.Where(i => i.PlaceholderPath is not null && !_idsChecked.Contains(i.Key)))
        {
            _idsChecked.Add(item.Key);
            var ids = PlaceholderItemIds(item.PlaceholderPath!, item.IsMovie);
            if (ids.Count > 0 && !ids.All(item.BarItemIds.Contains))
            {
                _tracking.UpdateMemory(item.Key, m => m.PlaceholderItemIds = ids, readAgain: true);
            }
        }

        // The cleanup "at start" runs after the first read that reached every service.
        if (!_startupCleanupDone && _tracking.LastFullReadComplete)
        {
            _startupCleanupDone = await CleanupAsync(ct).ConfigureAwait(false) >= 0;
        }
    }
}
