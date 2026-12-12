using System.Net.Mime;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>Admin actions on cards. The elevation policy is enforced by Jellyfin for every route here.</summary>
[ApiController]
[Route("DownloadProgress/Admin/Items")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class AdminActionsController : ControllerBase
{
    private readonly AdminActions _actions;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminActionsController"/> class.
    /// </summary>
    /// <param name="actions">Actions.</param>
    public AdminActionsController(AdminActions actions) => _actions = actions;

    /// <summary>Runs an action on a card.</summary>
    /// <param name="body">Card key, action and (for waiting) days.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    [HttpPost("Action")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Tracking.ActionResult>> Run([FromBody] ActionRequest body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (string.IsNullOrEmpty(body.Key) || body.Key.Length > 64 || !Enum.TryParse<AdminAction>(body.Action, ignoreCase: false, out var action)
            || !Enum.IsDefined(action) || body.RootFolder?.Length > 512 || body.ProfileId <= 0)
        {
            return BadRequest(new { errors = new List<string> { "Unknown card or action." } });
        }

        return await _actions.RunAsync(body.Key, action, body.Days, body.RootFolder, body.ProfileId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gets the folders Seerr can send this card's request into (for Approve and "Add to Radarr/Sonarr").</summary>
    /// <param name="key">Card key.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The folders; an empty list when Seerr has no server for the kind.</returns>
    [HttpGet("Targets")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<TargetsResponse>> Targets([FromQuery] string key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 64)
        {
            return BadRequest(new { errors = new List<string> { "Unknown card." } });
        }

        try
        {
            var targets = await _actions.GetTargetsAsync(key, cancellationToken).ConfigureAwait(false);
            return new TargetsResponse
            {
                Folders = targets?.Folders.Select(f => new TargetFolderDto(f.Name, f.Path, f.ProfileName, f.ProfileId, f.Suggested)).ToList() ?? [],
                Profiles = targets?.Profiles.Select(p => new TargetProfileDto(p.Id, p.Name)).ToList() ?? [],
            };
        }
        catch (Clients.ServiceException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { errors = new List<string> { $"{ex.Service} did not answer ({ex.Reason})." } });
        }
    }

    /// <summary>Runs "search again" or "approve" on every card of a tab it applies to (chosen on the server).</summary>
    /// <param name="body">Action and tab.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A summary.</returns>
    [HttpPost("Bulk")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<Tracking.ActionResult>> Bulk([FromBody] BulkRequest body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!Enum.TryParse<AdminAction>(body.Action, ignoreCase: false, out var action) || action is not (AdminAction.SearchAgain or AdminAction.Approve or AdminAction.RemoveRequest)
            || !Enum.TryParse<Tab>(body.Tab, ignoreCase: false, out var tab) || !Enum.IsDefined(tab))
        {
            return BadRequest(new { errors = new List<string> { "Unknown action or tab." } });
        }

        return await _actions.RunBulkAsync(action, tab, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>A bulk action request.</summary>
public sealed class BulkRequest
{
    /// <summary>Gets or sets the action name (SearchAgain or Approve).</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Gets or sets the tab name.</summary>
    public string Tab { get; set; } = string.Empty;
}

/// <summary>An action request.</summary>
public sealed class ActionRequest
{
    /// <summary>Gets or sets the card key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the action name.</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Gets or sets the days (20, 30 or 60) for MarkWaiting.</summary>
    public int? Days { get; set; }

    /// <summary>Gets or sets the root folder for Approve and AddToArr (one of the folders from Targets); empty keeps Seerr's choice.</summary>
    public string? RootFolder { get; set; }

    /// <summary>Gets or sets the quality profile for Approve and AddToArr (one of the profiles from Targets); only together with <see cref="RootFolder"/>.</summary>
    public int? ProfileId { get; set; }
}

/// <summary>The folders a request can go into.</summary>
public sealed class TargetsResponse
{
    /// <summary>Gets or sets the folders.</summary>
#pragma warning disable CA1002, CA2227 // response DTO
    public List<TargetFolderDto> Folders { get; set; } = [];

    /// <summary>Gets or sets every quality profile of the server.</summary>
    public List<TargetProfileDto> Profiles { get; set; } = [];
#pragma warning restore CA1002, CA2227
}

/// <summary>One folder.</summary>
/// <param name="Name">Short name.</param>
/// <param name="Path">Path (sent back as RootFolder).</param>
/// <param name="Profile">Its default quality profile.</param>
/// <param name="ProfileId">That profile's id.</param>
/// <param name="Suggested">Seerr's choice.</param>
public sealed record TargetFolderDto(string Name, string Path, string? Profile, int ProfileId, bool Suggested);

/// <summary>One quality profile.</summary>
/// <param name="Id">Id (sent back as ProfileId).</param>
/// <param name="Name">Name.</param>
public sealed record TargetProfileDto(int Id, string Name);
