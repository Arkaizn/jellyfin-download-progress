using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Webhooks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>
/// Inbound webhooks from Seerr, Radarr and Sonarr. A call never changes state by itself: it only asks the
/// plugin to re-check the real state from the services. Calls without the shared secret get 401 and do
/// nothing.
/// </summary>
[ApiController]
[Route("DownloadProgress/Webhook")]
[AllowAnonymous]
public class WebhookController : ControllerBase
{
    private const int MaxBodyBytes = 256 * 1024;
    private readonly SecretStore _secrets;
    private readonly IWebhookSink _sink;
    private readonly ILogger<WebhookController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebhookController"/> class.
    /// </summary>
    /// <param name="secrets">Secrets.</param>
    /// <param name="sink">Where accepted calls go.</param>
    /// <param name="logger">Logger.</param>
    public WebhookController(SecretStore secrets, IWebhookSink sink, ILogger<WebhookController> logger)
    {
        _secrets = secrets;
        _sink = sink;
        _logger = logger;
    }

    /// <summary>Receives a webhook.</summary>
    /// <param name="source">seerr, radarr or sonarr.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>204 when accepted.</returns>
    [HttpPost("{source}")]
    [RequestSizeLimit(MaxBodyBytes)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Receive([FromRoute] string source, CancellationToken cancellationToken)
    {
        if (!WebhookSources.TryParse(source, out var kind))
        {
            return NotFound();
        }

        if (!WebhookAuth.IsAuthorized(Request.Headers.Authorization.ToString(), _secrets))
        {
            _logger.LogWarning("Rejected a {Source} webhook without the shared secret", kind);
            return Unauthorized();
        }

        using var reader = new StreamReader(Request.Body);
        var body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        _logger.LogInformation("Webhook from {Source} accepted", kind);
        _sink.Accept(kind, body);
        return NoContent();
    }
}
