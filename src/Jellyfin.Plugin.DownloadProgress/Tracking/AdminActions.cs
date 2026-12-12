using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Admin actions on a card.</summary>
public enum AdminAction
{
    /// <summary>Approve the pending Seerr request(s).</summary>
    Approve,

    /// <summary>Decline the pending Seerr request(s).</summary>
    Decline,

    /// <summary>Remove the download, blocklist the release and search for another.</summary>
    BlocklistAndSearch,

    /// <summary>Ask Radarr/Sonarr to search again (no blocklist).</summary>
    SearchAgain,

    /// <summary>Pause the download in the client.</summary>
    Pause,

    /// <summary>Resume the download in the client.</summary>
    Resume,

    /// <summary>Remove the download (no blocklist, no new search).</summary>
    Remove,

    /// <summary>Move to "waiting for release" and search again after N days.</summary>
    MarkWaiting,

    /// <summary>Delete the Seerr request(s) and the Radarr/Sonarr entry, only while nothing is downloaded for it (never files,
    /// never monitoring). "Only in Seerr": the Seerr request only.</summary>
    RemoveRequest,

    /// <summary>A title imported but not in Jellyfin yet: scan its folder in Jellyfin now.</summary>
    ScanNow,

    /// <summary>"Only in Seerr": have Seerr send the request to Radarr/Sonarr again (optionally into another folder, with another profile).</summary>
    AddToArr,

    /// <summary>"Missing" (monitored, never searched): start a search, nothing else.</summary>
    SearchMissing,

    /// <summary>A title only in Radarr/Sonarr (no Seerr request): delete its entry there, only while nothing is downloaded for it.</summary>
    RemoveFromArr,
}

/// <summary>Result shown on the card.</summary>
/// <param name="Ok">Whether it worked.</param>
/// <param name="Message">Plain-language result.</param>
public sealed record ActionResult(bool Ok, string Message);

/// <summary>Runs admin actions against the services. Callers must have checked that the user is an admin.</summary>
public sealed class AdminActions
{
    /// <summary>Allowed "waiting for release" retry delays in days; 0 puts the title on hold (no automatic search).</summary>
    public static readonly IReadOnlySet<int> WaitingDays = new HashSet<int> { 0, 20, 30, 60, 90, 180, 365 };

    /// <summary>The "waiting until" of a title on hold: a date that never comes due.</summary>
    public static readonly DateTimeOffset OnHoldUntil = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Whether a retry date means "on hold".</summary>
    /// <param name="until">Retry date.</param>
    /// <returns>True when on hold.</returns>
    public static bool IsOnHold(DateTimeOffset? until) => until >= OnHoldUntil;

    private readonly ServiceHttp _http;
    private readonly TrackingService _tracking;
    private readonly TimeProvider _time;
    private readonly ILogger<AdminActions> _logger;
    private readonly Placeholders.ImportScans _scans;
    private readonly TitleRemoval _removal;
    private readonly SeerrTargets _targets;
    private readonly SeerrResend _resend;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminActions"/> class.
    /// </summary>
    /// <param name="http">HTTP layer.</param>
    /// <param name="tracking">Tracking.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="scans">Scans of imported titles.</param>
    public AdminActions(ServiceHttp http, TrackingService tracking, TimeProvider time, ILogger<AdminActions> logger, Placeholders.ImportScans scans)
    {
        _scans = scans;
        _http = http;
        _tracking = tracking;
        _time = time;
        _logger = logger;
        _removal = new TitleRemoval(http, logger);
        _targets = new SeerrTargets(http);
        _resend = new SeerrResend(http, _removal, logger);
    }

    /// <summary>Runs an action on the card with this key.</summary>
    /// <param name="key">Card key (looked up among the current cards; nothing else is accepted).</param>
    /// <param name="action">Action.</param>
    /// <param name="days">Days for <see cref="AdminAction.MarkWaiting"/>.</param>
    /// <param name="rootFolder">Root folder for <see cref="AdminAction.Approve"/> and <see cref="AdminAction.AddToArr"/>; null keeps Seerr's choice.</param>
    /// <param name="profileId">Quality profile for the same actions, together with <paramref name="rootFolder"/>; null takes that folder's default.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ActionResult> RunAsync(string key, AdminAction action, int? days, string? rootFolder, int? profileId, CancellationToken cancellationToken)
    {
        var item = _tracking.Current.Items.FirstOrDefault(i => i.Key == key);
        if (item is null)
        {
            return new ActionResult(false, "This card no longer exists.");
        }

        if (item.NotSearched && action is AdminAction.SearchAgain or AdminAction.MarkWaiting)
        {
            return new ActionResult(false, "Radarr/Sonarr does not search for this title: fix it there first.");
        }

        var refusal = action switch
        {
            AdminAction.SearchMissing when item.Attention != AttentionReason.Missing => "Radarr/Sonarr already searches for this title.",
            AdminAction.AddToArr when item.Attention != AttentionReason.NotInArr || item.SeerrRequestIds.Count == 0 => "This title is not waiting to be added to Radarr/Sonarr.",
            AdminAction.RemoveRequest when item.Step == Step.PendingApproval => "Decline the request instead.",
            AdminAction.RemoveRequest when item.ArrOnly => "This title has no Seerr request; remove it from Radarr/Sonarr instead.",
            AdminAction.RemoveFromArr when !item.ArrOnly => "This title has a Seerr request; use Remove request.",
            _ => null,
        };
        if (refusal is not null)
        {
            return new ActionResult(false, refusal);
        }

        try
        {
            var result = action switch
            {
                AdminAction.Approve => await ApproveAsync(item, rootFolder, profileId, cancellationToken).ConfigureAwait(false),
                AdminAction.Decline => await SeerrAsync(item, "decline", cancellationToken).ConfigureAwait(false),
                AdminAction.AddToArr => await AddToArrAsync(item, rootFolder, profileId, cancellationToken).ConfigureAwait(false),
                AdminAction.SearchMissing => await SearchAsync(item, cancellationToken).ConfigureAwait(false),
                AdminAction.BlocklistAndSearch => await RemoveAsync(item, blocklist: true, search: true, cancellationToken).ConfigureAwait(false),
                AdminAction.Remove => await RemoveAsync(item, blocklist: false, search: false, cancellationToken).ConfigureAwait(false),
                AdminAction.SearchAgain => await SearchAndResumeAsync(item, cancellationToken).ConfigureAwait(false),
                AdminAction.Pause => await PauseAsync(item, pause: true, cancellationToken).ConfigureAwait(false),
                AdminAction.Resume => await PauseAsync(item, pause: false, cancellationToken).ConfigureAwait(false),
                AdminAction.MarkWaiting => MarkWaiting(item, days),
                AdminAction.RemoveRequest or AdminAction.RemoveFromArr =>
                    await _removal.RemoveAsync(item, _tracking.Current.Items.Where(i => i.Key != item.Key).ToList(), null, cancellationToken).ConfigureAwait(false),
                AdminAction.ScanNow => await _scans.ScanNowAsync(item.Key, cancellationToken).ConfigureAwait(false),
                _ => new ActionResult(false, "Unknown action."),
            };
            _tracking.RequestFullRead(followUps: true);
            return result;
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning("{Action} on a card failed: {Service} {Reason}", action, ex.Service, ex.Reason);
            return new ActionResult(false, string.Create(CultureInfo.InvariantCulture, $"{ex.Service} did not accept it ({ex.Reason})."));
        }
    }

    /// <summary>
    /// The cards a bulk action applies to, chosen on the server from the current state: "search again" for the titles
    /// on the Active (searching, also "not found") or Waiting tab that Radarr/Sonarr has but no download for, "approve" for pending requests.
    /// </summary>
    /// <param name="items">Current cards.</param>
    /// <param name="action">Action (only <see cref="AdminAction.SearchAgain"/> and <see cref="AdminAction.Approve"/>).</param>
    /// <param name="tab">The tab the admin is on.</param>
    /// <returns>The cards; empty for any other action.</returns>
    public static IReadOnlyList<TrackedItem> BulkTargets(IEnumerable<TrackedItem> items, AdminAction action, Tab tab)
    {
        ArgumentNullException.ThrowIfNull(items);
        return action switch
        {
            AdminAction.SearchAgain when tab is Tab.Active or Tab.Waiting =>
                items.Where(i => i.Tab == tab && i.Step is Step.Searching or Step.WaitingForRelease && i.ArrId is not null && !i.NotSearched).ToList(),
            AdminAction.Approve when tab == Tab.Requested =>
                items.Where(i => i.Step == Step.PendingApproval && i.SeerrRequestIds.Count > 0).ToList(),
            AdminAction.RemoveRequest when tab == Tab.Requested =>
                items.Where(i => i.Tab == Tab.Requested && i.NotSearched && i.Attention != AttentionReason.NotMonitored
                    && i.Step != Step.PendingApproval && i.SeerrRequestIds.Count > 0).ToList(), // not monitored: no buttons, no bulk
            _ => [],
        };
    }

    /// <summary>
    /// The Seerr requests "Remove request" deletes: the card's own ones, except a request another card that is not
    /// finished also belongs to (Seerr cannot delete part of a request, for example one season of two).
    /// </summary>
    /// <param name="item">The card being removed.</param>
    /// <param name="items">All current cards.</param>
    /// <returns>The request ids to delete, and how many are kept.</returns>
    public static (IReadOnlyList<int> Delete, int Kept) RequestsToDelete(TrackedItem item, IEnumerable<TrackedItem> items)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(items);
        var shared = items.Where(i => i.Key != item.Key && i.Tab != Tab.Ready).SelectMany(i => i.SeerrRequestIds).ToHashSet();
        var delete = item.SeerrRequestIds.Distinct().Where(id => !shared.Contains(id)).ToList();
        return (delete, item.SeerrRequestIds.Distinct().Count() - delete.Count);
    }

    /// <summary>
    /// The Seerr requests to delete for a set of cards removed together: those not shared with a card outside the set
    /// (a request for seasons 4 to 10 goes when all of its season cards are in the set).
    /// </summary>
    /// <param name="targets">The cards removed together.</param>
    /// <param name="items">All cards.</param>
    /// <returns>Request ids to delete, and the target cards that keep a request.</returns>
    public static (IReadOnlyList<int> Delete, IReadOnlyList<string> Kept) RequestsToDelete(IReadOnlyCollection<TrackedItem> targets, IEnumerable<TrackedItem> items)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(items);
        var keys = targets.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var shared = items.Where(i => !keys.Contains(i.Key) && i.Tab != Tab.Ready).SelectMany(i => i.SeerrRequestIds).ToHashSet();
        var delete = targets.SelectMany(t => t.SeerrRequestIds).Distinct().Where(id => !shared.Contains(id)).Order().ToList();
        var kept = targets.Where(t => t.SeerrRequestIds.Any(shared.Contains) || t.SeerrRequestIds.Count == 0).Select(t => t.Key).ToList();
        return (delete, kept);
    }

    /// <summary>
    /// Deletes the Seerr requests of several cards at once, and Seerr's media data of each title left without a
    /// request. Only Seerr is touched. Used by "Remove all requests" and the cleanup after a delete in Radarr/Sonarr.
    /// </summary>
    /// <param name="targets">The cards.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Cards whose requests are gone, and cards that failed or keep a shared request.</returns>
    public async Task<(int Done, int Failed)> RemoveRequestsAsync(IReadOnlyCollection<TrackedItem> targets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var (delete, kept) = RequestsToDelete(targets, _tracking.Current.Items);
        var gone = new HashSet<int>();
        foreach (var id in delete)
        {
            try
            {
                await Send(ServiceKind.Seerr, HttpMethod.Delete, $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}", null, null, cancellationToken).ConfigureAwait(false);
                gone.Add(id);
            }
            catch (ServiceException ex) when (ex.StatusCode == 404)
            {
                gone.Add(id); // already deleted
            }
            catch (ServiceException ex)
            {
                _logger.LogWarning("Deleting Seerr request {Id} failed: {Reason}", id, ex.Reason);
            }
        }

        var done = targets.Where(t => !kept.Contains(t.Key) && t.SeerrRequestIds.All(gone.Contains)).ToList();
        foreach (var title in done.Where(t => t.TmdbId is not null).DistinctBy(t => (t.IsMovie, t.TmdbId)))
        {
            try
            {
                await _removal.ClearSeerrMediaAsync(title, cancellationToken).ConfigureAwait(false);
            }
            catch (ServiceException ex)
            {
                _logger.LogWarning("Clearing Seerr's media data for {Key} failed: {Reason}", title.Key, ex.Reason);
            }
        }

        _tracking.RequestFullRead(followUps: true);
        return (done.Count, targets.Count - done.Count);
    }

    /// <summary>Runs "search again" or "approve" on every card of a tab it applies to.</summary>
    /// <param name="action">Action.</param>
    /// <param name="tab">Tab.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A summary.</returns>
    public async Task<ActionResult> RunBulkAsync(AdminAction action, Tab tab, CancellationToken cancellationToken)
    {
        var targets = BulkTargets(_tracking.Current.Items, action, tab);
        if (targets.Count == 0)
        {
            return new ActionResult(false, "Nothing on this tab to do that for.");
        }

        int done = 0, failed = 0;
        if (action == AdminAction.RemoveRequest)
        {
            return await RemoveAllAsync(targets, cancellationToken).ConfigureAwait(false);
        }

        if (action == AdminAction.SearchAgain)
        {
            // Radarr takes all films in one command; Sonarr searches season by season.
            var movieIds = targets.Where(i => i.IsMovie).Select(i => i.ArrId!.Value).Distinct().ToArray();
            if (movieIds.Length > 0)
            {
                try
                {
                    await Send(ServiceKind.Radarr, HttpMethod.Post, "/api/v3/command", null, new { name = "MoviesSearch", movieIds }, cancellationToken).ConfigureAwait(false);
                    done += targets.Count(i => i.IsMovie);
                    foreach (var movie in targets.Where(i => i.IsMovie))
                    {
                        _tracking.UpdateMemory(movie.Key, m => m.WaitingUntil = null);
                    }
                }
                catch (ServiceException)
                {
                    failed += targets.Count(i => i.IsMovie);
                }
            }

            targets = targets.Where(i => !i.IsMovie).ToList();
        }

        foreach (var item in targets)
        {
            try
            {
                var r = action switch
                {
                    AdminAction.Approve => await SeerrAsync(item, "approve", cancellationToken).ConfigureAwait(false),
                    _ => await SearchAndResumeAsync(item, cancellationToken).ConfigureAwait(false),
                };
                if (r.Ok)
                {
                    done++;
                }
                else
                {
                    failed++;
                }
            }
            catch (ServiceException)
            {
                failed++;
            }
        }

        if (failed > 0)
        {
            _logger.LogWarning("Bulk {Action}: {Failed} of {Total} failed", action, failed, done + failed);
        }

        _tracking.RequestFullRead(followUps: true);
        var verb = action == AdminAction.Approve ? "Approved" : "Search started for";
        var text = string.Create(CultureInfo.InvariantCulture, $"{verb} {done} title{(done == 1 ? string.Empty : "s")}");
        return new ActionResult(done > 0, failed > 0 ? string.Create(CultureInfo.InvariantCulture, $"{text}; {failed} failed.") : text + ".");
    }

    // "Search again" also ends a manual wait or hold, so the card returns to the Requested tab.
    private async Task<ActionResult> SearchAndResumeAsync(TrackedItem item, CancellationToken ct)
    {
        var result = await SearchAsync(item, ct).ConfigureAwait(false);
        if (result.Ok)
        {
            _tracking.UpdateMemory(item.Key, m => m.WaitingUntil = null);
        }

        return result;
    }

    /// <summary>Asks Radarr/Sonarr to search for a title (also used by the waiting-for-release retry task).</summary>
    /// <param name="item">Item.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ActionResult> SearchAsync(TrackedItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.ArrId is not int arrId)
        {
            return new ActionResult(false, "Radarr/Sonarr does not have this title yet.");
        }

        if (item.IsMovie)
        {
            await Send(ServiceKind.Radarr, HttpMethod.Post, "/api/v3/command", null, new { name = "MoviesSearch", movieIds = new[] { arrId } }, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await Send(ServiceKind.Sonarr, HttpMethod.Post, "/api/v3/command", null, new { name = "SeasonSearch", seriesId = arrId, seasonNumber = item.SeasonNumber ?? 0 }, cancellationToken).ConfigureAwait(false);
        }

        return new ActionResult(true, "Search started.");
    }

    private async Task<ActionResult> SeerrAsync(TrackedItem item, string verb, CancellationToken ct)
    {
        if (item.Step != Step.PendingApproval || item.SeerrRequestIds.Count == 0)
        {
            return new ActionResult(false, "There is no pending request.");
        }

        foreach (var id in item.SeerrRequestIds)
        {
            await Send(ServiceKind.Seerr, HttpMethod.Post, $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}/{verb}", null, null, ct).ConfigureAwait(false);
        }

        return new ActionResult(true, verb == "approve" ? "Approved." : "Declined.");
    }

    private async Task<ActionResult> RemoveAsync(TrackedItem item, bool blocklist, bool search, CancellationToken ct)
    {
        var ids = item.Downloads.SelectMany(d => d.QueueIds).Distinct().Select(i => (int)i).ToArray();
        if (ids.Length == 0)
        {
            return new ActionResult(false, "There is no download to remove.");
        }

        var query = new List<KeyValuePair<string, string>>
        {
            new("removeFromClient", "true"),
            new("blocklist", blocklist ? "true" : "false"),
            new("skipRedownload", search ? "false" : "true"),
        };
        await Send(item.IsMovie ? ServiceKind.Radarr : ServiceKind.Sonarr, HttpMethod.Delete, "/api/v3/queue/bulk", query, new { ids }, ct).ConfigureAwait(false);
        return new ActionResult(true, blocklist ? "Release blocklisted; searching for another one." : "Download removed.");
    }

    private async Task<ActionResult> PauseAsync(TrackedItem item, bool pause, CancellationToken ct)
    {
        var done = 0;
        foreach (var dl in item.Downloads)
        {
            switch (dl.Client)
            {
                case ClientKind.Sabnzbd:
                    await Send(ServiceKind.Sabnzbd, HttpMethod.Get, "/api",
                        [new("mode", "queue"), new("name", pause ? "pause" : "resume"), new("value", dl.ClientId)], null, ct).ConfigureAwait(false);
                    done++;
                    break;
                case ClientKind.QBittorrent:
                    // qBittorrent 5 renamed pause/resume to stop/start.
                    await _http.PostFormAsync(ServiceKind.QBittorrent, pause ? "/api/v2/torrents/stop" : "/api/v2/torrents/start",
                        [new("hashes", dl.ClientId.ToLowerInvariant())], ct).ConfigureAwait(false);
                    done++;
                    break;
            }
        }

        return done == 0
            ? new ActionResult(false, "This download is in a client the plugin cannot control.")
            : new ActionResult(true, pause ? "Paused." : "Resumed.");
    }

    private ActionResult MarkWaiting(TrackedItem item, int? days)
    {
        if (days is not int d || !WaitingDays.Contains(d))
        {
            return new ActionResult(false, "Choose 20 days, 1, 2, 3 or 6 months, 1 year, or on hold.");
        }

        if (item.Downloads.Count > 0)
        {
            return new ActionResult(false, "Remove the download first; a running download would bring the card straight back.");
        }

        var until = d == 0 ? OnHoldUntil : _time.GetUtcNow().AddDays(d);
        var text = d == 0 ? "On hold: no automatic search until you search again." : string.Create(CultureInfo.InvariantCulture, $"Waiting; searching again on {until:yyyy-MM-dd}.");
        return _tracking.UpdateMemory(item.Key, m => m.WaitingUntil = until)
            ? new ActionResult(true, text)
            : new ActionResult(false, "This card no longer exists.");
    }

    /// <summary>
    /// "Remove all requests": titles only in Seerr lose their Seerr requests together (a request shared by several of
    /// them goes once all are removed); every other title goes one by one with the no-files rule, and titles with
    /// files (or with other seasons still on their way) are skipped and counted.
    /// </summary>
    private async Task<ActionResult> RemoveAllAsync(IReadOnlyList<TrackedItem> targets, CancellationToken ct)
    {
        var seerrOnly = targets.Where(t => t.Attention == AttentionReason.NotInArr || t.ArrId is null).ToList();
        var (done, failed) = seerrOnly.Count > 0 ? await RemoveRequestsAsync(seerrOnly, ct).ConfigureAwait(false) : (0, 0);
        var keys = targets.Select(t => t.Key).ToHashSet(StringComparer.Ordinal);
        var others = _tracking.Current.Items.Where(i => !keys.Contains(i.Key)).ToList();
        var series = new HashSet<int>();
        var skipped = 0;
        foreach (var item in targets.Except(seerrOnly))
        {
            try
            {
                var r = await _removal.RemoveAsync(item, others, series, ct).ConfigureAwait(false);
                if (r.Ok)
                {
                    done++;
                }
                else if (r.Message is TitleRemoval.FilesError or TitleRemoval.OtherSeasonsError)
                {
                    skipped++;
                }
                else
                {
                    failed++;
                }
            }
            catch (ServiceException ex)
            {
                _logger.LogWarning("Removing {Key} failed: {Service} {Reason}", item.Key, ex.Service, ex.Reason);
                failed++;
            }
        }

        _tracking.RequestFullRead(followUps: true);
        var text = string.Create(CultureInfo.InvariantCulture, $"Removed {done} title{(done == 1 ? string.Empty : "s")}");
        if (skipped > 0)
        {
            text += string.Create(CultureInfo.InvariantCulture, $"; skipped {skipped} with downloaded files (or other seasons on their way)");
        }

        if (failed > 0)
        {
            text += string.Create(CultureInfo.InvariantCulture, $"; {failed} failed");
        }

        return new ActionResult(done > 0, text + ". No files deleted.");
    }

    /// <summary>Reads where Seerr can send this card's request: the folders of its default server for the kind.</summary>
    /// <param name="key">Card key.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The targets, or null when the card does not exist or Seerr has no server for the kind.</returns>
    public async Task<ApproveTargets?> GetTargetsAsync(string key, CancellationToken cancellationToken)
    {
        var item = _tracking.Current.Items.FirstOrDefault(i => i.Key == key);
        return item is null || item.SeerrRequestIds.Count == 0 ? null : await _targets.GetAsync(item, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ActionResult> ApproveAsync(TrackedItem item, string? rootFolder, int? profileId, CancellationToken ct)
    {
        if (item.Step != Step.PendingApproval || item.SeerrRequestIds.Count == 0)
        {
            return new ActionResult(false, "There is no pending request.");
        }

        var folder = await ChosenFolderAsync(item, rootFolder, profileId, ct).ConfigureAwait(false);
        if (folder.Error is not null)
        {
            return new ActionResult(false, folder.Error);
        }

        foreach (var id in item.SeerrRequestIds)
        {
            if (folder.Target is { } t)
            {
                await PutFolderAsync(id, t, ct).ConfigureAwait(false);
            }

            await Send(ServiceKind.Seerr, HttpMethod.Post, $"/api/v1/request/{id.ToString(CultureInfo.InvariantCulture)}/approve", null, null, ct).ConfigureAwait(false);
        }

        return new ActionResult(true, "Approved.");
    }

    // "Only in Seerr": the request is approved but Radarr/Sonarr lost it; Seerr gets it again (see SeerrResend).
    private async Task<ActionResult> AddToArrAsync(TrackedItem item, string? rootFolder, int? profileId, CancellationToken ct)
    {
        var folder = await ChosenFolderAsync(item, rootFolder, profileId, ct).ConfigureAwait(false);
        if (folder.Error is not null)
        {
            return new ActionResult(false, folder.Error);
        }

        // a lost series takes all its seasons along: every season card of the show that is only in Seerr goes together,
        // else Sonarr gets the series back with only this season monitored and the others look "not monitored"
        var ids = item.IsMovie
            ? item.SeerrRequestIds
            : [.. item.SeerrRequestIds.Concat(_tracking.Current.Items
                .Where(i => !i.IsMovie && i.TvdbId == item.TvdbId && i.Attention == AttentionReason.NotInArr)
                .SelectMany(i => i.SeerrRequestIds))
                .Distinct()];
        return await _resend.SendAgainAsync(item, ids, folder.Target, ct).ConfigureAwait(false);
    }

    // A chosen folder and profile must still be ones Seerr offers (targets can change while the dialog is open).
    private async Task<(ApproveChoice? Target, string? Error)> ChosenFolderAsync(TrackedItem item, string? rootFolder, int? profileId, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(rootFolder))
        {
            return (null, profileId is null ? null : "Pick a folder together with the quality profile.");
        }

        var targets = await _targets.GetAsync(item, ct).ConfigureAwait(false);
        return SeerrTargets.Choose(targets, rootFolder, profileId);
    }

    // Seerr's request edit (pending requests only): the same seasons, now with server, folder and the chosen profile.
    private async Task PutFolderAsync(int requestId, ApproveChoice target, CancellationToken ct)
    {
        var r = await _resend.ReadRequestAsync(requestId, ct).ConfigureAwait(false);
        object body = r.IsTv
            ? new { mediaType = "tv", seasons = r.Seasons, serverId = target.ServerId, profileId = target.ProfileId, rootFolder = target.Folder }
            : new { mediaType = "movie", serverId = target.ServerId, profileId = target.ProfileId, rootFolder = target.Folder };
        await Send(ServiceKind.Seerr, HttpMethod.Put, $"/api/v1/request/{requestId.ToString(CultureInfo.InvariantCulture)}", null, body, ct).ConfigureAwait(false);
    }

    private async Task Send(ServiceKind service, HttpMethod method, string path, IEnumerable<KeyValuePair<string, string>>? query, object? body, CancellationToken ct)
    {
        using var _ = await _http.SendAsync(service, method, path, query, body, ct).ConfigureAwait(false);
    }
}
