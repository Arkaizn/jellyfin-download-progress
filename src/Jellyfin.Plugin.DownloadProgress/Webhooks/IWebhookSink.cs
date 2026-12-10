namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>Receives authenticated webhook calls. The body is untrusted: read IDs from it, never state.</summary>
public interface IWebhookSink
{
    /// <summary>Accepts one call; must return quickly.</summary>
    /// <param name="source">Sender.</param>
    /// <param name="body">Raw body (untrusted).</param>
    void Accept(WebhookSource source, string body);
}
