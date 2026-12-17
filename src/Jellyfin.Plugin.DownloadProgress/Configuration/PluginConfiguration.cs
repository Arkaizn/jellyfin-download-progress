using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>
/// Non-secret settings. Jellyfin serves this object to admins through its plugin configuration API,
/// so it must never hold a key, password or webhook URL: those live in <see cref="SecretStore"/>.
/// </summary>
#pragma warning disable CA1002, CA2227 // XmlSerializer needs settable List<T>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Gets or sets the Seerr base URL, for example http://seerr:5055.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Radarr base URL.</summary>
    public string RadarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Sonarr base URL.</summary>
    public string SonarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Radarr address as admins' browsers reach it, for "Open in Radarr" (empty: the Radarr URL).</summary>
    public string RadarrLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Sonarr address as admins' browsers reach it, for "Open in Sonarr" (empty: the Sonarr URL).</summary>
    public string SonarrLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the SABnzbd address as admins' browsers reach it, for the card's SABnzbd link (empty: the SABnzbd URL).</summary>
    public string SabnzbdLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent address as admins' browsers reach it, for the card's qBittorrent link (empty: the qBittorrent URL).</summary>
    public string QbittorrentLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the SABnzbd base URL.</summary>
    public string SabnzbdUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent Web UI base URL.</summary>
    public string QbittorrentUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent user name (the password is a secret).</summary>
    public string QbittorrentUsername { get; set; } = string.Empty;

    /// <summary>Gets or sets how long a download without a request must run before it gets a placeholder.</summary>
    public int GracePeriodSeconds { get; set; } = 30;

    /// <summary>Gets or sets how long finished items stay on the Ready tab.</summary>
    public int ReadyRetentionHours { get; set; } = 24;

    /// <summary>Gets or sets after how many days of searching without a release a title moves to the Not found tab.</summary>
    public int NotFoundAfterDays { get; set; } = 30;

    /// <summary>
    /// Gets or sets a value indicating whether a film without a digital or physical release date gets an estimated
    /// digital release: its cinema date plus <see cref="EstimateDigitalAfterDays"/>. Off by default.
    /// </summary>
    public bool EstimateDigitalRelease { get; set; }

    /// <summary>Gets or sets how many days after the cinema release the estimated digital release lies.</summary>
    public int EstimateDigitalAfterDays { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether the "On its way" home row also shows titles nothing searches for
    /// (not in Radarr/Sonarr, or not monitored there). Off by default: those are not on their way.
    /// </summary>
    public bool ShowNotSearchedInHomeRow { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether deleting a film or series in Radarr/Sonarr also deletes its Seerr
    /// request (and Seerr's media data for it). Off by default. Needs the Radarr/Sonarr webhooks.
    /// </summary>
    public bool DeleteSeerrRequestOnArrDelete { get; set; }

    /// <summary>
    /// Gets or sets the states the "On its way" home row leaves out (see <see cref="RowStates"/>). Empty: all shown.
    /// </summary>
#pragma warning disable CA1002, CA2227 // XML-serialized configuration needs a settable List
    public List<string> HiddenRowStates { get; set; } = [];
#pragma warning restore CA1002, CA2227

    /// <summary>Gets or sets a value indicating whether the requester gets the ready alert.</summary>
    public bool NotifyRequester { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether all admins get the ready alert.</summary>
    public bool NotifyAdmins { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether outbound webhook messages carry the requester's name.</summary>
    public bool WebhookIncludeRequesterName { get; set; } = true;

    /// <summary>Gets or sets the host an admin confirmed for the generic outbound webhook.</summary>
    public string GenericWebhookConfirmedHost { get; set; } = string.Empty;

    /// <summary>Gets or sets the folder that holds all placeholders (one sub-folder per library).</summary>
    public string PlaceholderRoot { get; set; } = string.Empty;

    /// <summary>Gets or sets the mapping of Radarr/Sonarr root folders to Jellyfin libraries.</summary>
    public List<LibraryMapping> LibraryMappings { get; set; } = [];
}
#pragma warning restore CA1002, CA2227
