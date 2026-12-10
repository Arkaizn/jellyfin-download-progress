using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Scheduled task: when a "waiting for release" retry date comes, asks Radarr/Sonarr to search again.</summary>
public sealed class RetryWaitingTask : IScheduledTask
{
    private readonly TrackingService _tracking;
    private readonly AdminActions _actions;
    private readonly TimeProvider _time;
    private readonly ILogger<RetryWaitingTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="RetryWaitingTask"/> class.
    /// </summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="actions">Actions.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public RetryWaitingTask(TrackingService tracking, AdminActions actions, TimeProvider time, ILogger<RetryWaitingTask> logger)
    {
        _tracking = tracking;
        _actions = actions;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "Search again for titles waiting for release";

    /// <inheritdoc />
    public string Description => "Asks Radarr/Sonarr to search for titles an admin marked as waiting for release, once their retry date has come.";

    /// <inheritdoc />
    public string Category => "Download Progress";

    /// <inheritdoc />
    public string Key => "DownloadProgressRetryWaiting";

    /// <inheritdoc />
    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var keys = _tracking.TakeDueRetries(_time.GetUtcNow());
        for (var i = 0; i < keys.Count; i++)
        {
            var item = _tracking.Current.Items.FirstOrDefault(x => x.Key == keys[i]);
            if (item is not null)
            {
                var result = await _actions.SearchAsync(item, cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Waiting-for-release retry for {Title}: {Message}", item.Title, result.Message);
            }

            progress.Report(100.0 * (i + 1) / keys.Count);
        }

        if (keys.Count > 0)
        {
            _tracking.RequestFullRead(followUps: true);
        }
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() =>
        [new TaskTriggerInfo { Type = TaskTriggerInfoType.IntervalTrigger, IntervalTicks = TimeSpan.FromHours(1).Ticks }];
}
