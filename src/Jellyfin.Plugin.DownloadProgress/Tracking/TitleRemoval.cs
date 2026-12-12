using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// "Remove request" and "Remove from Radarr/Sonarr": deletes a title's Seerr request(s) and its Radarr/Sonarr entry,
/// but only while nothing is downloaded for it. Never deletes files and never changes monitoring. The checks come
/// first, then Radarr/Sonarr, then Seerr, so a refusal or a failed check changes nothing.
/// </summary>
public sealed class TitleRemoval
{
    /// <summary>The error when files exist.</summary>
    public const string FilesError = "Can't delete, there are already downloaded files.";

    /// <summary>The error when other seasons of the show are still on their way.</summary>
    public const string OtherSeasonsError = "Can't delete: other seasons of this show are still on their way, and removing it here would stop them too. Remove this season in Sonarr or Seerr yourself.";

    private readonly ServiceHttp _http;
    private readonly ILogger _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TitleRemoval"/> class.
    /// </summary>
    /// <param name="http">HTTP layer.</param>
    /// <param name="logger">Logger.</param>
    public TitleRemoval(ServiceHttp http, ILogger logger)
    {
        _http = http;
        _logger = logger;
    }

    /// <summary>
    /// Removes one card's title. Only in Seerr: the Seerr request(s) only. Only in Radarr/Sonarr (no request): the
    /// Radarr/Sonarr entry only. Otherwise both, Radarr/Sonarr first.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="others">The other cards that stay (for shared requests and other seasons of the same show).</param>
    /// <param name="removedSeries">Sonarr series already deleted in the same run (bulk); their seasons skip the delete.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ActionResult> RemoveAsync(TrackedItem item, IReadOnlyCollection<TrackedItem> others, ISet<int>? removedSeries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(others);
        if (item.Downloads.Count > 0)
        {
            return new ActionResult(false, "Remove the download first.");
        }

        var arrDelete = item.ArrId is int && item.Attention != AttentionReason.NotInArr;
        if (!arrDelete && item.ArrOnly)
        {
            return new ActionResult(false, "Radarr/Sonarr does not have this title.");
        }

        if (arrDelete)
        {
            var refusal = await CheckArrAsync(item, others, cancellationToken).ConfigureAwait(false);
            if (refusal is not null)
            {
                return new ActionResult(false, refusal);
            }
        }

        var (delete, kept) = AdminActions.RequestsToDelete(item, others);
        if (!arrDelete && delete.Count == 0)
        {
            return new ActionResult(false, kept > 0
                ? "The Seerr request also covers other seasons that are not done, so it stays. Remove it in Seerr."
                : "This title has no Seerr request to delete.");
        }

        if (arrDelete && !(removedSeries?.Contains(item.ArrId!.Value) ?? false))
        {
            await DeleteArrAsync(item, cancellationToken).ConfigureAwait(false);
            if (!item.IsMovie)
            {
                removedSeries?.Add(item.ArrId!.Value);
            }
        }

        foreach (var id in delete)
        {
            try
            {
                await Send(ServiceKind.Seerr, HttpMethod.Delete, $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}", null, cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceException ex) when (ex.StatusCode == 404)
            {
                // already gone
            }
        }

        if (delete.Count > 0 && kept == 0)
        {
            try
            {
                await ClearSeerrMediaAsync(item, cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceException ex)
            {
                _logger.LogWarning("Clearing Seerr's media data for {Key} failed: {Reason}", item.Key, ex.Reason);
            }
        }

        var arr = item.IsMovie ? "Radarr" : "Sonarr";
        var text = (arrDelete, delete.Count > 0) switch
        {
            (true, true) => $"Seerr request and {arr} entry deleted; no files deleted.",
            (true, false) => $"{arr} entry deleted; no files deleted.",
            _ => "Seerr request deleted.",
        };
        return new ActionResult(true, kept > 0 ? text + " One Seerr request stays: it also covers other seasons." : text);
    }

    /// <summary>Reads Radarr/Sonarr: refuses when files exist, or when other seasons of the show are still tracked.</summary>
    private async Task<string?> CheckArrAsync(TrackedItem item, IReadOnlyCollection<TrackedItem> others, CancellationToken ct)
    {
        var id = item.ArrId!.Value.ToString(CultureInfo.InvariantCulture);
        if (item.IsMovie)
        {
            using var movie = await _http.GetJsonAsync(ServiceKind.Radarr, $"/api/v3/movie/{id}", null, ct).ConfigureAwait(false);
            return Bool(movie.RootElement, "hasFile") ? FilesError : null;
        }

        using var episodes = await _http.GetJsonAsync(ServiceKind.Sonarr, "/api/v3/episode", [new("seriesId", id)], ct).ConfigureAwait(false);
        if (episodes.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new ServiceException(ServiceKind.Sonarr, "unexpected answer", 200);
        }

        if (episodes.RootElement.EnumerateArray().Any(e => Bool(e, "hasFile")))
        {
            return FilesError;
        }

        var otherSeasons = others.Any(o => o.Key != item.Key && !o.IsMovie && o.TvdbId == item.TvdbId && o.Tab != Tab.Ready);
        return otherSeasons ? OtherSeasonsError : null;
    }

    private async Task DeleteArrAsync(TrackedItem item, CancellationToken ct)
    {
        var id = item.ArrId!.Value.ToString(CultureInfo.InvariantCulture);
        if (item.IsMovie)
        {
            await Send(ServiceKind.Radarr, HttpMethod.Delete, $"/api/v3/movie/{id}", [new("deleteFiles", "false"), new("addImportExclusion", "false")], ct).ConfigureAwait(false);
        }
        else
        {
            await Send(ServiceKind.Sonarr, HttpMethod.Delete, $"/api/v3/series/{id}", [new("deleteFiles", "false"), new("addImportListExclusion", "false")], ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Seerr keeps a title's media entry (status, seasons) after its requests are gone; while it says "processing" or
    /// "partly available", a new request is refused. Cleared only when no request is left on it. Seerr only.
    /// </summary>
    /// <param name="item">The card.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    internal async Task ClearSeerrMediaAsync(TrackedItem item, CancellationToken cancellationToken)
    {
        if (item.TmdbId is not int tmdb)
        {
            return;
        }

        var path = string.Create(CultureInfo.InvariantCulture, $"/api/v1/{(item.IsMovie ? "movie" : "tv")}/{tmdb}");
        using var doc = await _http.GetJsonAsync(ServiceKind.Seerr, path, null, cancellationToken).ConfigureAwait(false);
        if (!doc.RootElement.TryGetProperty("mediaInfo", out var media) || media.ValueKind != JsonValueKind.Object
            || !media.TryGetProperty("id", out var mediaId) || mediaId.ValueKind != JsonValueKind.Number)
        {
            return;
        }

        if (media.TryGetProperty("requests", out var left) && left.ValueKind == JsonValueKind.Array && left.GetArrayLength() > 0)
        {
            return;
        }

        await Send(ServiceKind.Seerr, HttpMethod.Delete, string.Create(CultureInfo.InvariantCulture, $"/api/v1/media/{mediaId.GetInt32()}"), null, cancellationToken).ConfigureAwait(false);
    }

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private async Task Send(ServiceKind service, HttpMethod method, string path, IEnumerable<KeyValuePair<string, string>>? query, CancellationToken ct)
    {
        using var _ = await _http.SendAsync(service, method, path, query, null, ct).ConfigureAwait(false);
    }
}
