using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>Temporary sink until the reconciler exists: logs the event type only.</summary>
public sealed class LoggingWebhookSink : IWebhookSink
{
    private readonly ILogger<LoggingWebhookSink> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoggingWebhookSink"/> class.
    /// </summary>
    /// <param name="logger">Logger.</param>
    public LoggingWebhookSink(ILogger<LoggingWebhookSink> logger) => _logger = logger;

    /// <inheritdoc />
    public void Accept(WebhookSource source, string body)
    {
        _logger.LogInformation("Webhook from {Source} accepted ({Length} bytes)", source, body?.Length ?? 0);
    }
}
