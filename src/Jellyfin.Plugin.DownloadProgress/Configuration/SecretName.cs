namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>Every secret the plugin stores. Only the server ever reads their values.</summary>
public enum SecretName
{
    /// <summary>Seerr API key.</summary>
    SeerrApiKey,

    /// <summary>Radarr API key.</summary>
    RadarrApiKey,

    /// <summary>Sonarr API key.</summary>
    SonarrApiKey,

    /// <summary>SABnzbd full API key.</summary>
    SabnzbdApiKey,

    /// <summary>qBittorrent Web UI password.</summary>
    QbittorrentPassword,

    /// <summary>Discord webhook URL (it carries Discord's token).</summary>
    DiscordWebhookUrl,

    /// <summary>Generic HTTPS webhook URL.</summary>
    GenericWebhookUrl,

    /// <summary>Shared secret Seerr/Radarr/Sonarr send with their webhooks (generated, shown to admins).</summary>
    InboundWebhookSecret,

    /// <summary>Key for the placeholder marker HMAC (generated, never shown).</summary>
    MarkerKey,

    /// <summary>Web push VAPID private key (generated, never shown).</summary>
    VapidPrivateKey,
}
