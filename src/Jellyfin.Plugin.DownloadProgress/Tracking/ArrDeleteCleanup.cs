using System.Collections.Concurrent;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// With the setting on: after Radarr/Sonarr says a film or series was deleted, the Seerr request of every card whose
/// title was in Radarr/Sonarr shortly before and is now gone from it is deleted (with Seerr's media data for it).
/// What is gone comes from Radarr/Sonarr's own answer, never from the webhook body. Files, Radarr, Sonarr and
/// Jellyfin are not touched.
/// </summary>
public sealed class ArrDeleteCleanup : IHostedService
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly TrackingService _tracking;
    private readonly AdminActions _actions;
    private readonly IConfigProvider _config;
    private readonly TimeProvider _time;
    private readonly ILogger<ArrDeleteCleanup> _logger;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _inArr = new(StringComparer.Ordinal);
    private int _busy;

    /// <summary>Initializes a new instance of the <see cref="ArrDeleteCleanup"/> class.</summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="actions">Admin actions.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public ArrDeleteCleanup(TrackingService tracking, AdminActions actions, IConfigProvider config, TimeProvider time, ILogger<ArrDeleteCleanup> logger)
    {
        _tracking = tracking;
        _actions = actions;
        _config = config;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _tracking.Reconciled += OnReconciled;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _tracking.Reconciled -= OnReconciled;
        return Task.CompletedTask;
    }

    /// <summary>
    /// The cards whose Seerr request goes: Radarr/Sonarr said this film or series was deleted within the last
    /// 10 minutes, the card was in Radarr/Sonarr shortly before, and a complete read now finds it gone there.
    /// </summary>
    /// <param name="items">Current cards.</param>
    /// <param name="lastInArr">When each card was last seen in Radarr/Sonarr.</param>
    /// <param name="deletes">Titles Radarr/Sonarr said were deleted (movie or series key), with when.</param>
    /// <param name="complete">Whether the read reached every service (a failed read proves nothing).</param>
    /// <param name="now">Now.</param>
    /// <returns>The cards.</returns>
    public static IReadOnlyList<TrackedItem> Targets(IEnumerable<TrackedItem> items, IReadOnlyDictionary<string, DateTimeOffset> lastInArr, IReadOnlyDictionary<string, DateTimeOffset> deletes, bool complete, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(lastInArr);
        ArgumentNullException.ThrowIfNull(deletes);
        if (!complete)
        {
            return [];
        }

        return items.Where(i => i.ArrId is null && i.SeerrRequestIds.Count > 0 && i.Step != Step.PendingApproval
                && deletes.TryGetValue(Title(i), out var at) && now - at <= Window
                && lastInArr.TryGetValue(i.Key, out var seen) && seen >= at - Window)
            .ToList();
    }

    private static string Title(TrackedItem i) => i.IsMovie || i.TvdbId is not int tvdb ? i.Key : ItemKeys.Series(tvdb);

    private void OnReconciled(object? sender, ReconcileResult result)
    {
        var now = _time.GetUtcNow();
        foreach (var item in result.Items.Where(i => i.ArrId is not null))
        {
            _inArr[item.Key] = now;
        }

        foreach (var key in _inArr.Where(x => now - x.Value > Window * 3).Select(x => x.Key).ToList())
        {
            _inArr.TryRemove(key, out _);
        }

        if (!_config.Current.DeleteSeerrRequestOnArrDelete)
        {
            _tracking.ForgetArrDeletes(DateTimeOffset.MaxValue); // a delete while the setting is off never counts later
            return;
        }

        _tracking.ForgetArrDeletes(now - Window);

        var targets = Targets(result.Items, _inArr, _tracking.ArrDeletes, _tracking.LastFullReadComplete, now);
        if (targets.Count == 0 || Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        foreach (var t in targets)
        {
            _inArr.TryRemove(t.Key, out _); // once only, whatever the outcome
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var (done, failed) = await _actions.RemoveRequestsAsync(targets, CancellationToken.None).ConfigureAwait(false);
                _logger.LogInformation("Deleted in Radarr/Sonarr: Seerr requests removed for {Done} title(s), {Failed} not", done, failed);
            }
#pragma warning disable CA1031 // logged; the cards stay and can be removed by hand
            catch (Exception ex)
            {
                _logger.LogWarning("Removing Seerr requests after a delete failed: {Error}", ex.GetType().Name);
            }
#pragma warning restore CA1031
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        });
    }
}
