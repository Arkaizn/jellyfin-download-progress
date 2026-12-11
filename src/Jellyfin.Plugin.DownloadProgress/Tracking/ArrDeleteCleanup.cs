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
    private readonly ConcurrentDictionary<string, byte> _busy = new(StringComparer.Ordinal);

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

    /// <summary>The cards whose Seerr request goes: gone from Radarr/Sonarr now, in it since shortly before the delete.</summary>
    /// <param name="items">Current cards.</param>
    /// <param name="lastInArr">When each card was last seen in Radarr/Sonarr.</param>
    /// <param name="lastDelete">When Radarr/Sonarr last said a title was deleted.</param>
    /// <param name="now">Now.</param>
    /// <returns>The cards.</returns>
    public static IReadOnlyList<TrackedItem> Targets(IEnumerable<TrackedItem> items, IReadOnlyDictionary<string, DateTimeOffset> lastInArr, DateTimeOffset? lastDelete, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(lastInArr);
        if (lastDelete is not { } at || now - at > Window)
        {
            return [];
        }

        return items.Where(i => i.Attention == AttentionReason.NotInArr && i.ArrId is null && i.SeerrRequestIds.Count > 0
                && lastInArr.TryGetValue(i.Key, out var seen) && seen >= at - Window)
            .ToList();
    }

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
            return;
        }

        foreach (var item in Targets(result.Items, _inArr, _tracking.LastArrDelete, now))
        {
            if (!_busy.TryAdd(item.Key, 0))
            {
                continue;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var r = await _actions.RunAsync(item.Key, AdminAction.RemoveRequest, null, CancellationToken.None).ConfigureAwait(false);
                    _logger.LogInformation("Deleted in Radarr/Sonarr: Seerr request of {Key}: {Result}", item.Key, r.Message);
                }
#pragma warning disable CA1031 // logged; the card stays and can be removed by hand
                catch (Exception ex)
                {
                    _logger.LogWarning("Removing the Seerr request of {Key} failed: {Error}", item.Key, ex.GetType().Name);
                }
#pragma warning restore CA1031
                finally
                {
                    _inArr.TryRemove(item.Key, out _);
                    _busy.TryRemove(item.Key, out _);
                }
            });
        }
    }
}
