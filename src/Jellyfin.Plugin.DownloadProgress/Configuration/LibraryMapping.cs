namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>
/// Maps one Radarr or Sonarr root folder to the Jellyfin library its titles show up in.
/// </summary>
public class LibraryMapping
{
    /// <summary>Gets or sets the arr app: "radarr" or "sonarr".</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Gets or sets the root folder path as Radarr/Sonarr reports it.</summary>
    public string RootFolder { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the same folder as Jellyfin sees it (paths differ when the apps run in different
    /// containers, for example /media/movies in Radarr and /data/movies in Jellyfin).
    /// </summary>
    public string JellyfinPath { get; set; } = string.Empty;

    /// <summary>Gets or sets an optional quality profile id that overrides the root folder rule.</summary>
    public int? QualityProfileId { get; set; }

    /// <summary>Gets or sets the Jellyfin library (virtual folder) name.</summary>
    public string LibraryName { get; set; } = string.Empty;
}
