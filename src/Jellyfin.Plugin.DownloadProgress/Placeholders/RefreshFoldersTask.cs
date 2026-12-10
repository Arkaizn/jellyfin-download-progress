using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>
/// Scheduled task: refreshes the placeholder folders and the mapped Radarr/Sonarr root folders, each
/// without descending into existing titles. A catch-up for anything a webhook missed; also how the
/// targeted refresh is measured on a large library.
/// </summary>
public sealed class RefreshFoldersTask : IScheduledTask
{
    private readonly TargetedRefresh _refresh;
    private readonly IConfigProvider _config;
    private readonly ILogger<RefreshFoldersTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RefreshFoldersTask"/> class.
    /// </summary>
    /// <param name="refresh">Targeted refresh.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="logger">Logger.</param>
    public RefreshFoldersTask(TargetedRefresh refresh, IConfigProvider config, ILogger<RefreshFoldersTask> logger)
    {
        _refresh = refresh;
        _config = config;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Refresh download and placeholder folders";

    /// <inheritdoc />
    public string Key => "DownloadProgressRefreshFolders";

    /// <inheritdoc />
    public string Description => "Looks for new or removed titles in the placeholder folders and the Radarr/Sonarr root folders only, without a library scan.";

    /// <inheritdoc />
    public string Category => "Download Progress";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var paths = FolderPaths(_config.Current).ToList();
        for (var i = 0; i < paths.Count; i++)
        {
            var result = await _refresh.RefreshAsync(paths[i], cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Folder refresh {Path}: {Found} in {Ms} ms", paths[i], result.Found, (long)result.Elapsed.TotalMilliseconds);
            progress.Report(100.0 * (i + 1) / paths.Count);
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        return [new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(6).Ticks }];
    }

    private static IEnumerable<string> FolderPaths(PluginConfiguration c)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in c.LibraryMappings)
        {
            if (!string.IsNullOrEmpty(c.PlaceholderRoot))
            {
                var ph = PlaceholderPaths.LibraryFolder(c.PlaceholderRoot, m.LibraryName);
                if (seen.Add(ph))
                {
                    yield return ph;
                }
            }

            if (!string.IsNullOrEmpty(m.JellyfinPath) && seen.Add(m.JellyfinPath))
            {
                yield return m.JellyfinPath;
            }
        }
    }
}
