using Jellyfin.Plugin.DownloadProgress.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>Serves the web client. The script and stylesheet are public (index.html loads them before sign-in) and hold no data.</summary>
[ApiController]
[Route("DownloadProgress/Web")]
public class WebController : ControllerBase
{
    /// <summary>The script.</summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("client.js")]
    [AllowAnonymous]
    public ActionResult Script() => Asset("client.js", "text/javascript; charset=utf-8");

    /// <summary>The stylesheet.</summary>
    /// <returns>CSS.</returns>
    [HttpGet("client.css")]
    [AllowAnonymous]
    public ActionResult Style() => Asset("client.css", "text/css; charset=utf-8");

    /// <summary>The service worker for web push. Public (browsers fetch it without Jellyfin's sign-in) and holds no data.</summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("sw.js")]
    [AllowAnonymous]
    public ActionResult ServiceWorker() => Asset("sw.js", "text/javascript; charset=utf-8");

    /// <summary>A logo for the quick-open pills (Radarr, Sonarr, SABnzbd, qBittorrent). Public, holds no data.</summary>
    /// <param name="name">radarr, sonarr, sabnzbd or qbittorrent.</param>
    /// <returns>SVG.</returns>
    [HttpGet("logo-{name}.svg")]
    [AllowAnonymous]
    public ActionResult Logo([FromRoute] string name)
    {
        if (name is not ("radarr" or "sonarr" or "sabnzbd" or "qbittorrent"))
        {
            return NotFound();
        }

        // an SVG opened on its own could run script: forbid everything but its own inline styles
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'";
        return Asset($"logo-{name}.svg", "image/svg+xml");
    }

    /// <summary>The Downloads page, as hosted by Plugin Pages: a mount point the script fills.</summary>
    /// <returns>HTML fragment.</returns>
    [HttpGet("Page")]
    [Authorize]
    public ContentResult Page()
    {
        Response.Headers.CacheControl = "no-cache";
        return new ContentResult
        {
            ContentType = "text/html; charset=utf-8",
            Content = "<div id=\"jdp-downloads-page\" class=\"jdp-page\"></div>",
        };
    }

    private ActionResult Asset(string name, string type)
    {
        var bytes = WebAssets.Get(name);
        if (bytes is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = Request.Query.ContainsKey("v") ? "public, max-age=31536000, immutable" : "no-cache";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(bytes, type);
    }
}
