using System.Net.Mime;
using Jellyfin.Plugin.DownloadProgress.Placeholders;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>"Scan library" on the Downloads page (admins).</summary>
[ApiController]
[Route("DownloadProgress/Admin/Libraries")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class LibraryScanController : ControllerBase
{
    private readonly LibraryScans _scans;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryScanController"/> class.
    /// </summary>
    /// <param name="scans">Library scans.</param>
    public LibraryScanController(LibraryScans scans) => _scans = scans;

    /// <summary>Gets every library and its scan (Jellyfin's own percent while it scans).</summary>
    /// <returns>The libraries.</returns>
    [HttpGet("Scans")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LibraryScan>> Get()
    {
        Response.Headers.CacheControl = "no-store";
        return Ok(_scans.Current());
    }

    /// <summary>Starts a scan of one library, or of all of them when no id is given.</summary>
    /// <param name="body">The library id, or none for all.</param>
    /// <returns>The libraries after starting.</returns>
    [HttpPost("Scan")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LibraryScan>> Start([FromBody] ScanRequest body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Ok(_scans.Start(body.Id));
    }

    /// <summary>Aborts the scan of one library, when it was started here and still waits or runs. Otherwise nothing happens.</summary>
    /// <param name="body">The library id.</param>
    /// <returns>The libraries afterwards.</returns>
    [HttpPost("Scan/Cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LibraryScan>> Cancel([FromBody] ScanRequest body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Ok(body.Id is { } id ? _scans.Cancel(id) : _scans.Current());
    }

    /// <summary>Stops Jellyfin's own scan of all libraries, as a whole, when it runs.</summary>
    /// <returns>The libraries afterwards.</returns>
    [HttpPost("Scan/StopFull")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public ActionResult<IReadOnlyList<LibraryScan>> StopFull() => Ok(_scans.StopFullScan());
}

/// <summary>A scan request.</summary>
public sealed class ScanRequest
{
    /// <summary>Gets or sets the library id; null scans every library.</summary>
    public Guid? Id { get; set; }
}
