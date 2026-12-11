using System.Text.Json;

namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>Reads the event type of a Radarr/Sonarr webhook body (untrusted: nothing else is taken from it).</summary>
public static class WebhookEvents
{
    /// <summary>Whether the body says a film or series was deleted (not a single file).</summary>
    /// <param name="body">Webhook body.</param>
    /// <returns>True for MovieDelete or SeriesDelete.</returns>
    public static bool IsTitleDelete(string? body)
    {
        if (string.IsNullOrEmpty(body) || body.Length > 256 * 1024)
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("eventType", out var e) && e.ValueKind == JsonValueKind.String
                && e.GetString() is "MovieDelete" or "SeriesDelete";
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
