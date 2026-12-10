using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>
/// Scheduled task (and at start): removes placeholders nothing needs any more, including ones the plugin lost
/// track of. Only folders whose marker verifies are touched; anything else is reported, never deleted. Runs only
/// after a full read that reached every service, so an outage never looks like "declined".
/// </summary>
public sealed class CleanupTask : IScheduledTask
{
    private readonly TrackingService _tracking;
    private readonly PlaceholderManager _manager;
    private readonly PlaceholderMarker _marker;
    private readonly IConfigProvider _config;
    private readonly ILogger<CleanupTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanupTask"/> class.
    /// </summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="manager">Placeholder manager.</param>
    /// <param name="marker">Marker.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="logger">Logger.</param>
    public CleanupTask(TrackingService tracking, PlaceholderManager manager, PlaceholderMarker marker, IConfigProvider config, ILogger<CleanupTask> logger)
    {
        _tracking = tracking;
        _manager = manager;
        _marker = marker;
        _config = config;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Clean up download placeholders";

    /// <inheritdoc />
    public string Key => "DownloadProgressCleanup";

    /// <inheritdoc />
    public string Description => "Removes placeholders of titles that were imported, declined, removed or moved to waiting for release. Never touches files it did not create.";

    /// <inheritdoc />
    public string Category => "Download Progress";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var root = _config.Current.PlaceholderRoot;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return;
        }

        if (!_tracking.LastFullReadComplete)
        {
            _logger.LogInformation("Placeholder cleanup skipped: not every service answered in the last read");
            return;
        }

        var keep = _tracking.Current.Items.Where(i => i.PlaceholderPath is not null).Select(i => Path.GetFullPath(i.PlaceholderPath!)).ToHashSet(StringComparer.Ordinal);
        var removed = 0;
        foreach (var folder in Candidates(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (keep.Contains(Path.GetFullPath(folder)) || _marker.Verify(root, folder) is null)
            {
                continue;
            }

            if (await _manager.RemoveAsync(root, folder, cancellationToken).ConfigureAwait(false))
            {
                removed++;
            }
        }

        _logger.LogInformation("Placeholder cleanup: {Count} removed", removed);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
        new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger },
        new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks },
    ];

    /// <summary>Title folders and season folders under the library folders (season folders first).</summary>
    /// <param name="root">Placeholder root.</param>
    /// <returns>Folders.</returns>
    internal static IEnumerable<string> Candidates(string root)
    {
        foreach (var library in Directory.EnumerateDirectories(root))
        {
            foreach (var title in Directory.EnumerateDirectories(library))
            {
                foreach (var season in Directory.EnumerateDirectories(title, "Season *"))
                {
                    yield return season;
                }

                if (!Directory.EnumerateDirectories(title).Any())
                {
                    yield return title; // films, and series folders left without seasons
                }
            }
        }
    }
}
