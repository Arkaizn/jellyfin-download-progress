using Jellyfin.Plugin.DownloadProgress.Placeholders;
using System.Globalization;
using System.Net.Mime;
using System.Security.Claims;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>The Downloads page data, for any signed-in user. What a user may see is decided in <see cref="Projection"/>.</summary>
[ApiController]
[Route("DownloadProgress")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
public class DownloadsController : ControllerBase
{
    private readonly ImportScans _scans;
    private readonly TrackingService _tracking;
    private readonly ViewerRegistry _viewers;
    private readonly IConfigProvider _config;
    private readonly ILibraryAccess _access;
    private readonly JellyfinEnhancedCheck? _enhanced;

    /// <summary>
    /// Initializes a new instance of the <see cref="DownloadsController"/> class.
    /// </summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="viewers">Viewers.</param>
    /// <param name="config">Configuration, for the admins' Radarr/Sonarr links.</param>
    /// <param name="scans">Scans of imported titles.</param>
    /// <param name="access">Library access of normal users.</param>
    /// <param name="enhanced">Jellyfin Enhanced check (its Calendar page).</param>
    public DownloadsController(TrackingService tracking, ViewerRegistry viewers, IConfigProvider config, ILibraryAccess access, ImportScans scans, JellyfinEnhancedCheck? enhanced = null)
    {
        _enhanced = enhanced;
        _scans = scans;
        _access = access;
        _tracking = tracking;
        _viewers = viewers;
        _config = config;
    }

    /// <summary>Gets the cards for the caller. Polled about every second while a progress view is open.</summary>
    /// <param name="watch">False for a background refresh that must not count as someone watching.</param>
    /// <returns>The cards, or 304 when nothing changed.</returns>
    [HttpGet("Items")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    public ActionResult<DownloadsResponse> GetItems([FromQuery] bool watch = true)
    {
        var (user, admin) = Caller();
        if (watch)
        {
            _viewers.Touch(user); // a progress view is on screen: live progress from the download clients
        }

        var state = _tracking.Current;
        var links = admin ? ArrLinks.From(_config.Current) : null;
        var (access, signature) = admin ? (UserAccess.Nothing, string.Empty) : _access.For(user);
        var config = _config.Current;
        var hidden = RowStates.Normalize(config.HiddenRowStates).ToList();
        var calendar = _enhanced?.CalendarPageOn() == true ? "#/calendar" : null;
        var row = (config.ShowNotSearchedInHomeRow ? "s" : "h") + (calendar is null ? "-" : "c") + string.Join(',', hidden);
        var etag = string.Create(CultureInfo.InvariantCulture, $"W/\"{state.Version}-{row}{(admin ? "a" + (uint)links!.GetHashCode() + "s" + _scans.Version : "u" + signature + "-" + user.ToString("N"))}\"");
        Response.Headers.CacheControl = "private, no-cache";
        Response.Headers.ETag = etag;
        if (Request.Headers.IfNoneMatch.Contains(etag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        var response = Projection.For(state, user, admin, links,
            admin ? null : i => Visibility.CanSee(i, access, config),
            admin ? null : i => Visibility.See(i, access, config) == Sight.NoAccess);
        response.RowShowsNotSearched = config.ShowNotSearchedInHomeRow;
        response.RowHidden = hidden;
        response.CalendarUrl = calendar;
        if (!admin)
        {
            // the film or series a card links to: only when this user may open it in Jellyfin
            foreach (var card in response.Items.Where(c => c.LibraryItemId is { } id && access.ItemVisible(id) != true))
            {
                card.LibraryItemId = null;
            }
        }

        if (admin)
        {
            var scans = _scans.Current;
            foreach (var card in response.Items)
            {
                if (card.Step == nameof(Step.WaitingForJellyfin) && scans.TryGetValue(card.Key, out var x)) // "Scan now" only while adding to Jellyfin
                {
                    card.Scan = new ScanDto(x.Attempts, x.LastAt, x.NextAt, x.Folder, x.Problem, x.Running);
                }
            }
        }

        return response;
    }

    /// <summary>
    /// Gets the active count for the sidebar entry (does not count as watching). Normal users count only their own
    /// requests, as the Downloads page shows them only those.
    /// </summary>
    /// <returns>Counts.</returns>
    [HttpGet("Count")]
    public ActionResult<object> GetCount()
    {
        var (user, admin) = Caller();
        // the badge counts the Active tab without the "Not found" section (titles that search for weeks)
        var items = _tracking.Current.Items.Where(i => i.Tab == Tab.Active && !i.NotFound).ToList();
        if (!admin)
        {
            var access = _access.For(user).Access;
            var config = _config.Current;
            items = items.Where(i => Visibility.CanSee(i, access, config)).ToList();
        }

        var mine = items.Count(i => i.Requesters.Any(r => r.JellyfinUserId == user));
        return new { Active = admin ? items.Count : mine, Mine = mine, _tracking.Current.Version };
    }

    private (Guid User, bool Admin) Caller()
    {
        var id = User.FindFirstValue("Jellyfin-UserId");
        var user = Guid.TryParse(id, CultureInfo.InvariantCulture, out var g) ? g : Guid.Empty;
        return (user, User.IsInRole("Administrator"));
    }
}
