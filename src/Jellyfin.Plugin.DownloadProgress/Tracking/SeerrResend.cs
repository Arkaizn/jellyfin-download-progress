using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>One Seerr request as read before it is made again.</summary>
/// <param name="Id">Request id.</param>
/// <param name="IsTv">A show request.</param>
/// <param name="Seasons">Its seasons (shows).</param>
/// <param name="UserId">Seerr id of the requester.</param>
/// <param name="Is4k">A 4K request.</param>
internal sealed record ResendRequest(int Id, bool IsTv, IReadOnlyList<int> Seasons, int? UserId, bool Is4k);

/// <summary>
/// "Add to Radarr/Sonarr" for an "Only in Seerr" card: Seerr (3.5) re-sends nothing that is approved (retry is only
/// for failed requests, edits and approve only for pending ones; all answer 409). So each request of the card is
/// deleted and made again for the same user and seasons, with the chosen folder and profile; Seerr approves and sends
/// it as on any approval (decision 43). The old request goes first, else Seerr refuses the new one as a duplicate.
/// Nothing is written to Radarr/Sonarr by the plugin.
/// </summary>
public sealed class SeerrResend
{
    private readonly ServiceHttp _http;
    private readonly TitleRemoval _removal;
    private readonly ILogger _logger;
    private readonly TimeSpan _settle;

    // Seerr's request status values.
    private const int Pending = 1;
    private const int Failed = 4;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrResend"/> class.
    /// </summary>
    /// <param name="http">HTTP layer.</param>
    /// <param name="removal">Removal (for clearing Seerr's media data once no request is left).</param>
    /// <param name="logger">Logger.</param>
    /// <param name="settle">How long Seerr gets to send several new requests before failed ones are retried (default 3 s).</param>
    public SeerrResend(ServiceHttp http, TitleRemoval removal, ILogger logger, TimeSpan? settle = null)
    {
        _http = http;
        _removal = removal;
        _logger = logger;
        _settle = settle ?? TimeSpan.FromSeconds(3);
    }

    /// <summary>Makes Seerr requests again.</summary>
    /// <param name="item">The "Only in Seerr" card.</param>
    /// <param name="requestIds">The requests to make again: the card's, for a show also those of its other seasons only in Seerr.</param>
    /// <param name="target">Chosen folder and profile, or null for Seerr's defaults.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The result for the card.</returns>
    public async Task<ActionResult> SendAgainAsync(TrackedItem item, IReadOnlyCollection<int> requestIds, ApproveChoice? target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.TmdbId is not int tmdb)
        {
            return new ActionResult(false, "Seerr has no TMDB id for this title.");
        }

        var old = new List<ResendRequest>();
        ArgumentNullException.ThrowIfNull(requestIds);
        foreach (var id in requestIds.Distinct())
        {
            old.Add(await ReadRequestAsync(id, ct).ConfigureAwait(false));
        }

        foreach (var r in old)
        {
            await SendAsync(ServiceKind.Seerr, HttpMethod.Delete, $"/api/v1/request/{r.Id.ToString(CultureInfo.InvariantCulture)}", null, null, ct).ConfigureAwait(false);
        }

        try
        {
            await _removal.ClearSeerrMediaAsync(item, ct).ConfigureAwait(false);
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning("Clearing Seerr's media data for {Key} failed: {Reason}", item.Key, ex.Reason);
        }

        var made = new List<int>();
        try
        {
            foreach (var r in Merge(old))
            {
                using var answer = await _http.SendAsync(ServiceKind.Seerr, HttpMethod.Post, "/api/v1/request", null, NewRequest(item, tmdb, r, target), ct).ConfigureAwait(false);
                if (answer?.RootElement is not { ValueKind: JsonValueKind.Object } n || Int(n, "id") is not int id)
                {
                    continue;
                }

                made.Add(id);
                // an admin's request is approved at once; should Seerr keep it pending, it is approved here
                if (Int(n, "status") == Pending)
                {
                    await SendAsync(ServiceKind.Seerr, HttpMethod.Post, $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}/approve", null, null, ct).ConfigureAwait(false);
                }
            }

            // requests of several users for one show reach Sonarr at the same moment and one add can lose the race:
            // Seerr marks it failed, and failed requests are the ones Seerr retries
            if (made.Count > 1)
            {
                await Task.Delay(_settle, ct).ConfigureAwait(false);
                foreach (var id in made)
                {
                    var path = $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}";
                    using var now = await _http.GetJsonAsync(ServiceKind.Seerr, path, null, ct).ConfigureAwait(false);
                    if (Int(now.RootElement, "status") == Failed)
                    {
                        await SendAsync(ServiceKind.Seerr, HttpMethod.Post, path + "/retry", null, null, ct).ConfigureAwait(false);
                    }
                }
            }
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning("Requesting {Key} again failed: {Reason}", item.Key, ex.Reason);
            return new ActionResult(false, string.Create(CultureInfo.InvariantCulture, $"The old Seerr request was removed, but Seerr did not take the new one ({ex.Reason}). Request the title again in Seerr."));
        }

        return new ActionResult(true, item.IsMovie ? "Sent to Radarr." : "Sent to Sonarr.");
    }

    /// <summary>Reads one Seerr request: kind, seasons, requester and 4K flag.</summary>
    /// <param name="requestId">Request id.</param>
    /// <param name="ct">Cancellation.</param>
    /// <returns>The request.</returns>
    internal async Task<ResendRequest> ReadRequestAsync(int requestId, CancellationToken ct)
    {
        using var req = await _http.GetJsonAsync(ServiceKind.Seerr, $"/api/v1/request/{requestId.ToString(CultureInfo.InvariantCulture)}", null, ct).ConfigureAwait(false);
        var r = req.RootElement;
        var tv = r.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "tv";
        var seasons = r.TryGetProperty("seasons", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Where(x => x.TryGetProperty("seasonNumber", out var n) && n.ValueKind == JsonValueKind.Number).Select(x => x.GetProperty("seasonNumber").GetInt32()).ToList()
            : [];
        int? user = r.TryGetProperty("requestedBy", out var by) && by.ValueKind == JsonValueKind.Object && by.TryGetProperty("id", out var uid) && uid.ValueKind == JsonValueKind.Number
            ? uid.GetInt32()
            : null;
        var is4k = r.TryGetProperty("is4k", out var k) && k.ValueKind == JsonValueKind.True;
        return new ResendRequest(requestId, tv, seasons, user, is4k);
    }

    // One request per requester (and 4K flag) with all their seasons, so Seerr sends a show to Sonarr once.
    private static IEnumerable<ResendRequest> Merge(IEnumerable<ResendRequest> old) =>
        old.GroupBy(r => (r.UserId, r.Is4k))
            .Select(g => g.First() with { Seasons = [.. g.SelectMany(r => r.Seasons).Distinct().Order()] });

    private static int? Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static Dictionary<string, object> NewRequest(TrackedItem item, int tmdb, ResendRequest old, ApproveChoice? target)
    {
        var body = new Dictionary<string, object>(StringComparer.Ordinal) { ["mediaType"] = item.IsMovie ? "movie" : "tv", ["mediaId"] = tmdb };
        if (old.UserId is int user)
        {
            body["userId"] = user;
        }

        if (old.Is4k)
        {
            body["is4k"] = true;
        }

        if (!item.IsMovie)
        {
            body["seasons"] = old.Seasons.Count > 0 ? old.Seasons : [item.SeasonNumber ?? 0];
        }

        // a 4K request keeps Seerr's 4K server and its defaults; the folders offered are the normal server's
        if (target is { } t && !old.Is4k)
        {
            body["serverId"] = t.ServerId;
            body["profileId"] = t.ProfileId;
            body["rootFolder"] = t.Folder;
        }

        return body;
    }

    private async Task SendAsync(ServiceKind service, HttpMethod method, string path, IEnumerable<KeyValuePair<string, string>>? query, object? body, CancellationToken ct)
    {
        using var _ = await _http.SendAsync(service, method, path, query, body, ct).ConfigureAwait(false);
    }
}
