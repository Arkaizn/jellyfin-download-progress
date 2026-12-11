using System.Globalization;
using System.Net.Mime;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>"Open in Radarr/Sonarr" for Jellyfin's own item menu. Admins only (elevation policy).</summary>
[ApiController]
[Route("DownloadProgress/Admin/ArrLink")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class ArrLinkController : ControllerBase
{
    private readonly ILibraryManager _library;
    private readonly ItemArrLinks _links;
    private readonly ILogger<ArrLinkController> _logger;

    /// <summary>Initializes a new instance of the <see cref="ArrLinkController"/> class.</summary>
    /// <param name="library">Jellyfin library.</param>
    /// <param name="links">Lookup.</param>
    /// <param name="logger">Logger.</param>
    public ArrLinkController(ILibraryManager library, ItemArrLinks links, ILogger<ArrLinkController> logger)
    {
        _library = library;
        _links = links;
        _logger = logger;
    }

    /// <summary>Gets the Radarr/Sonarr links for a film, or for the series of a series, season or episode.</summary>
    /// <param name="itemId">The Jellyfin item id.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The links, or 204 when the title is not in Radarr/Sonarr.</returns>
    [HttpGet("{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult<ItemLinks>> Get([FromRoute] Guid itemId, CancellationToken cancellationToken)
    {
        var item = _library.GetItemById(itemId);
        var (isMovie, owner) = item switch
        {
            Movie m => (true, (BaseItem?)m),
            Series s => (false, s),
            Season s => (false, s.Series),
            Episode e => (false, e.Series),
            _ => (false, null),
        };
        var raw = owner?.GetProviderId(isMovie ? MediaBrowser.Model.Entities.MetadataProvider.Tmdb : MediaBrowser.Model.Entities.MetadataProvider.Tvdb);
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var providerId))
        {
            return NoContent();
        }

        try
        {
            var links = await _links.FindAsync(isMovie, providerId, cancellationToken).ConfigureAwait(false);
            return links is null ? NoContent() : links;
        }
        catch (ServiceException ex)
        {
            _logger.LogWarning("Radarr/Sonarr lookup for a menu link failed: {Reason}", ex.Message);
            return NoContent();
        }
    }
}
