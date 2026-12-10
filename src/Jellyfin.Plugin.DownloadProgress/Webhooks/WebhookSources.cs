namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>Who sent a webhook.</summary>
public enum WebhookSource
{
    /// <summary>Seerr.</summary>
    Seerr,

    /// <summary>Radarr.</summary>
    Radarr,

    /// <summary>Sonarr.</summary>
    Sonarr,
}

/// <summary>Parsing of the route value.</summary>
public static class WebhookSources
{
    /// <summary>Parses the route value, case-insensitive; only the three known sources.</summary>
    /// <param name="value">Route value.</param>
    /// <param name="source">The source.</param>
    /// <returns>Whether it is known.</returns>
    public static bool TryParse(string? value, out WebhookSource source)
    {
        source = default;
        switch (value?.ToLowerInvariant())
        {
            case "seerr": source = WebhookSource.Seerr; return true;
            case "radarr": source = WebhookSource.Radarr; return true;
            case "sonarr": source = WebhookSource.Sonarr; return true;
            default: return false;
        }
    }
}
