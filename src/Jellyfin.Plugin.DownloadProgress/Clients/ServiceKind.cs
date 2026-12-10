namespace Jellyfin.Plugin.DownloadProgress.Clients;

/// <summary>The external services the plugin talks to.</summary>
public enum ServiceKind
{
    /// <summary>Seerr.</summary>
    Seerr,

    /// <summary>Radarr.</summary>
    Radarr,

    /// <summary>Sonarr.</summary>
    Sonarr,

    /// <summary>SABnzbd.</summary>
    Sabnzbd,

    /// <summary>qBittorrent.</summary>
    QBittorrent,
}
