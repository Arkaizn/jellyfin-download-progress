using MediaBrowser.Model.Tasks;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>
/// Scheduled task (and at start): removes placeholders nothing needs any more, including ones the plugin lost
/// track of. Only folders whose marker verifies are touched; anything else is reported, never deleted. Runs only
/// after a full read that reached every service, so an outage never looks like "declined".
/// </summary>
public sealed class CleanupTask : IScheduledTask
{
    private readonly PlaceholderManager _manager;

    /// <summary>
    /// Initializes a new instance of the <see cref="CleanupTask"/> class.
    /// </summary>
    /// <param name="manager">Placeholder manager.</param>
    public CleanupTask(PlaceholderManager manager) => _manager = manager;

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
        await _manager.CleanupAsync(cancellationToken).ConfigureAwait(false);
        progress.Report(100);
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
    [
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
