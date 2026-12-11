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
            || !Enum.IsDefined(action))
        {
            return BadRequest(new { errors = new List<string> { "Unknown card or action." } });
        }

        return await _actions.RunAsync(body.Key, action, body.Days, cancellationToken).ConfigureAwait(false);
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
}
