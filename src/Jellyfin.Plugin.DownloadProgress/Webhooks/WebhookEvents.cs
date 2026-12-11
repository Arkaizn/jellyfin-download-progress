using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>
/// Reads which title a Radarr/Sonarr delete webhook names. The body is untrusted: the title only becomes a
/// candidate, and Radarr/Sonarr's own answer must still show it gone before anything happens.
/// </summary>
public static class WebhookEvents
{
    /// <summary>The title a film or series delete names (movie key or series key), or null for any other event.</summary>
    /// <param name="body">Webhook body.</param>
    /// <returns><c>movie:{tmdb}</c>, <c>tv:{tvdb}</c> or null.</returns>
    public static string? DeletedTitle(string? body)
    {
        if (string.IsNullOrEmpty(body) || body.Length > 256 * 1024)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("eventType", out var e) || e.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            return e.GetString() switch
            {
                "MovieDelete" => Id(root, "movie", "tmdbId") is int tmdb ? ItemKeys.Movie(tmdb) : null,
                "SeriesDelete" => Id(root, "series", "tvdbId") is int tvdb ? ItemKeys.Series(tvdb) : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static int? Id(JsonElement root, string obj, string field)
        => root.TryGetProperty(obj, out var o) && o.ValueKind == JsonValueKind.Object && o.TryGetProperty(field, out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var id) && id > 0 ? id : null;
}
