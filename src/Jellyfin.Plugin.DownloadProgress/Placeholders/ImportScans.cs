using System.Collections.Concurrent;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Where bringing one imported title into Jellyfin stands (shown to admins on its card).</summary>
/// <param name="Attempts">Scans so far.</param>
/// <param name="LastAt">When the last scan ran.</param>
/// <param name="NextAt">When the next one runs (null: none planned).</param>
/// <param name="Folder">The folder scanned, as Jellyfin sees it.</param>
/// <param name="Problem">Why it cannot be scanned, or what the last scan found.</param>
/// <param name="Running">Whether a scan runs right now.</param>
public sealed record ScanStatus(int Attempts, DateTimeOffset? LastAt, DateTimeOffset? NextAt, string? Folder, string? Problem, bool Running);

/// <summary>
/// Makes Jellyfin scan the folder of a title Radarr/Sonarr imported, when it does not show up by itself (for
/// example a library on a network share, where Jellyfin's real-time monitoring sees nothing, and Radarr/Sonarr's
/// own "update library" sends paths Jellyfin does not know). Scans right away, then again after 1, 2, 5, 10 and 30
/// minutes and every hour after that, until the title is in Jellyfin. Only that folder is scanned, never a library.
/// </summary>
public sealed class ImportScans
{
    private static readonly TimeSpan[] Backoff =
        [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(30)];

    private readonly TargetedRefresh _refresh;
    private readonly TrackingService _tracking;
    private readonly TimeProvider _time;
    private readonly ILogger<ImportScans> _logger;
    private readonly ILibraryManager _library;
    private readonly ConcurrentDictionary<string, ScanStatus> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ScanTarget> _targets = new(StringComparer.Ordinal);
    private long _version;

    /// <summary>Initializes a new instance of the <see cref="ImportScans"/> class.</summary>
    /// <param name="refresh">Targeted refresh.</param>
    /// <param name="tracking">Tracking.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="library">Library manager.</param>
    public ImportScans(TargetedRefresh refresh, TrackingService tracking, TimeProvider time, ILogger<ImportScans> logger, ILibraryManager library)
    {
        _library = library;
        _refresh = refresh;
        _tracking = tracking;
        _time = time;
        _logger = logger;
    }

    /// <summary>Gets a number that changes whenever a status changes (part of the Downloads page's ETag).</summary>
    public long Version => Interlocked.Read(ref _version);

    /// <summary>Gets the status of every title waiting for Jellyfin.</summary>
    public IReadOnlyDictionary<string, ScanStatus> Current => _status;

    /// <summary>How long to wait after the given number of scans.</summary>
    /// <param name="attempts">Scans so far (at least 1).</param>
    /// <returns>The wait.</returns>
    public static TimeSpan Delay(int attempts) => attempts >= 1 && attempts <= Backoff.Length ? Backoff[attempts - 1] : TimeSpan.FromHours(1);

    /// <summary>Takes the current titles waiting for Jellyfin and scans those that are due. Forgets the others.</summary>
    /// <param name="targets">Titles waiting for Jellyfin.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task RunDueAsync(IReadOnlyList<ScanTarget> targets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        foreach (var key in _status.Keys.Where(k => targets.All(t => t.Key != k)).ToList())
        {
            _status.TryRemove(key, out _);
            _targets.TryRemove(key, out _);
            Changed();
        }

        var now = _time.GetUtcNow();
        foreach (var t in targets)
        {
            _targets[t.Key] = t;
            var s = _status.GetValueOrDefault(t.Key);
            if (t.JellyfinPath is null)
            {
                Set(t.Key, new ScanStatus(s?.Attempts ?? 0, s?.LastAt, null, null, t.Problem, false));
                continue;
            }

            if (s is null || s.NextAt is null || s.NextAt <= now)
            {
                await ScanAsync(t, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>Scans one title now ("Scan now" on its card), whatever the schedule says.</summary>
    /// <param name="key">Card key.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ActionResult> ScanNowAsync(string key, CancellationToken cancellationToken)
    {
        if (!_targets.TryGetValue(key, out var t))
        {
            return new ActionResult(false, "This title is not waiting for Jellyfin.");
        }

        if (t.JellyfinPath is null)
        {
            return new ActionResult(false, t.Problem ?? "Its folder in Jellyfin is not known.");
        }

        var s = await ScanAsync(t, cancellationToken).ConfigureAwait(false);
        return s.Problem is null
            ? new ActionResult(true, $"Jellyfin scanned {s.Folder}.")
            : new ActionResult(false, s.Problem);
    }

    private async Task<ScanStatus> ScanAsync(ScanTarget t, CancellationToken ct)
    {
        var before = _status.GetValueOrDefault(t.Key);
        var attempts = (before?.Attempts ?? 0) + 1;
        Set(t.Key, new ScanStatus(attempts - 1, before?.LastAt, before?.NextAt, t.JellyfinPath, before?.Problem, true));
        string? problem = null;
        try
        {
            if (!Directory.Exists(t.JellyfinPath))
            {
                problem = $"Jellyfin does not see the folder {t.JellyfinPath} (yet).";
            }

            var result = await _refresh.RefreshAsync(t.JellyfinPath!, ct).ConfigureAwait(false);
            if (!result.Found)
            {
                problem = $"No Jellyfin library contains {t.JellyfinPath}.";
            }
            else
            {
                problem ??= OtherTitle(t);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
#pragma warning disable CA1031 // a failed scan is shown on the card and tried again
        catch (Exception ex)
        {
            _logger.LogWarning("Scanning the folder of {Key} failed: {Error}", t.Key, ex.GetType().Name);
            problem = "Jellyfin could not scan the folder: " + ex.GetType().Name + ".";
        }
#pragma warning restore CA1031

        var now = _time.GetUtcNow();
        var after = new ScanStatus(attempts, now, now + Delay(attempts), t.JellyfinPath, problem, false);
        Set(t.Key, after);
        _logger.LogInformation("Scanned the folder of {Key} (try {Attempts})", t.Key, attempts);
        _tracking.RequestFullRead();
        return after;
    }

    /// <summary>
    /// The folder is in Jellyfin, but as another title (Jellyfin matched it to other metadata), so the plugin, which
    /// looks titles up by their TMDB/TVDB id, never finds it.
    /// </summary>
    private string? OtherTitle(ScanTarget t)
    {
        var found = _library.FindByPath(t.JellyfinPath!, isFolder: true) as BaseItem;
        if (found is Folder folder && !t.IsMovie && found is not MediaBrowser.Controller.Entities.TV.Series)
        {
            found = folder.GetParents().OfType<MediaBrowser.Controller.Entities.TV.Series>().FirstOrDefault() ?? found;
        }

        if (found is null)
        {
            return null;
        }

        var (provider, wanted) = t.IsMovie ? (MetadataProvider.Tmdb, t.TmdbId) : (MetadataProvider.Tvdb, t.TvdbId);
        if (wanted is null || (found is not MediaBrowser.Controller.Entities.TV.Series && found is not MediaBrowser.Controller.Entities.Movies.Movie))
        {
            return null;
        }

        var has = found.GetProviderId(provider);
        return has == wanted.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
            ? null
            : $"Jellyfin has this folder as \"{found.Name}\" ({provider} {(string.IsNullOrEmpty(has) ? "none" : has)}), not as this title ({provider} {wanted}). Fix it with Identify on that title in Jellyfin.";
    }

    private void Set(string key, ScanStatus status)
    {
        if (_status.TryGetValue(key, out var old) && old == status)
        {
            return;
        }

        _status[key] = status;
        Changed();
    }

    private void Changed() => Interlocked.Increment(ref _version);
}
