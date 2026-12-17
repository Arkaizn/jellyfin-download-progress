using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Api;

#pragma warning disable CA1002, CA2227 // simple JSON DTOs

/// <summary>Settings as the admin page sees them. Holds no secret values.</summary>
public sealed class SettingsDto
{
    /// <summary>Gets or sets the Seerr URL.</summary>
    public string SeerrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Radarr URL.</summary>
    public string RadarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Sonarr URL.</summary>
    public string SonarrUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the SABnzbd URL.</summary>
    public string SabnzbdUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent URL.</summary>
    public string QbittorrentUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent user name.</summary>
    public string QbittorrentUsername { get; set; } = string.Empty;

    /// <summary>Gets or sets the grace period in seconds.</summary>
    public int GracePeriodSeconds { get; set; }

    /// <summary>Gets or sets the Ready retention in hours.</summary>
    public int ReadyRetentionHours { get; set; }

    /// <summary>Gets or sets after how many days without a release a title moves to Not found.</summary>
    public int NotFoundAfterDays { get; set; }

    /// <summary>Gets or sets a value indicating whether a film without a digital or physical release date gets an estimated digital release.</summary>
    public bool EstimateDigitalRelease { get; set; }

    /// <summary>Gets or sets how many days after the cinema release the estimated digital release lies.</summary>
    public int EstimateDigitalAfterDays { get; set; }

    /// <summary>Gets or sets the Radarr address for links (empty: the Radarr URL).</summary>
    public string RadarrLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the Sonarr address for links (empty: the Sonarr URL).</summary>
    public string SonarrLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the SABnzbd address for links (empty: the SABnzbd URL).</summary>
    public string SabnzbdLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets the qBittorrent address for links (empty: the qBittorrent URL).</summary>
    public string QbittorrentLinkUrl { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the requester is notified.</summary>
    public bool NotifyRequester { get; set; }

    /// <summary>Gets or sets a value indicating whether admins are notified.</summary>
    public bool NotifyAdmins { get; set; }

    /// <summary>Gets or sets a value indicating whether the home row also shows titles nothing searches for.</summary>
    public bool ShowNotSearchedInHomeRow { get; set; }

    /// <summary>Gets or sets a value indicating whether a delete in Radarr/Sonarr also deletes the Seerr request.</summary>
    public bool DeleteSeerrRequestOnArrDelete { get; set; }

    /// <summary>Gets or sets the states the home row leaves out.</summary>
#pragma warning disable CA1002, CA2227
    public List<string> HiddenRowStates { get; set; } = [];
#pragma warning restore CA1002, CA2227

    /// <summary>Gets or sets a value indicating whether outbound webhooks carry the requester's name.</summary>
    public bool WebhookIncludeRequesterName { get; set; }

    /// <summary>Gets or sets the confirmed generic webhook host.</summary>
    public string GenericWebhookConfirmedHost { get; set; } = string.Empty;

    /// <summary>Gets or sets the placeholder root folder.</summary>
    public string PlaceholderRoot { get; set; } = string.Empty;

    /// <summary>Gets or sets the library mappings.</summary>
    public List<LibraryMapping> LibraryMappings { get; set; } = [];

    /// <summary>Gets or sets which secrets are set (name to flag). Never values.</summary>
    public Dictionary<string, bool> SecretsSet { get; set; } = [];

    /// <summary>Gets or sets the inbound webhook secret, shown so admins can copy it into Seerr/Radarr/Sonarr.</summary>
    public string InboundWebhookSecret { get; set; } = string.Empty;

    /// <summary>Builds the DTO.</summary>
    /// <param name="c">Configuration.</param>
    /// <param name="secrets">Secret store.</param>
    /// <returns>The DTO.</returns>
    public static SettingsDto From(PluginConfiguration c, SecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(secrets);
        return new SettingsDto
        {
            SeerrUrl = c.SeerrUrl,
            RadarrUrl = c.RadarrUrl,
            SonarrUrl = c.SonarrUrl,
            SabnzbdUrl = c.SabnzbdUrl,
            QbittorrentUrl = c.QbittorrentUrl,
            QbittorrentUsername = c.QbittorrentUsername,
            GracePeriodSeconds = c.GracePeriodSeconds,
            ReadyRetentionHours = c.ReadyRetentionHours,
            NotFoundAfterDays = c.NotFoundAfterDays,
            EstimateDigitalRelease = c.EstimateDigitalRelease,
            EstimateDigitalAfterDays = c.EstimateDigitalAfterDays,
            RadarrLinkUrl = c.RadarrLinkUrl,
            SonarrLinkUrl = c.SonarrLinkUrl,
            SabnzbdLinkUrl = c.SabnzbdLinkUrl,
            QbittorrentLinkUrl = c.QbittorrentLinkUrl,
            NotifyRequester = c.NotifyRequester,
            NotifyAdmins = c.NotifyAdmins,
            ShowNotSearchedInHomeRow = c.ShowNotSearchedInHomeRow,
            DeleteSeerrRequestOnArrDelete = c.DeleteSeerrRequestOnArrDelete,
            HiddenRowStates = [.. RowStates.Normalize(c.HiddenRowStates)],
            WebhookIncludeRequesterName = c.WebhookIncludeRequesterName,
            GenericWebhookConfirmedHost = c.GenericWebhookConfirmedHost,
            PlaceholderRoot = c.PlaceholderRoot,
            LibraryMappings = c.LibraryMappings.Select(m => new LibraryMapping
            {
                Source = m.Source,
                RootFolder = m.RootFolder,
                JellyfinPath = m.JellyfinPath,
                QualityProfileId = m.QualityProfileId,
                LibraryName = m.LibraryName,
            }).ToList(),
            SecretsSet = secrets.Status()
                .Where(kv => SecretStore.AdminSettable.Contains(kv.Key))
                .ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            InboundWebhookSecret = secrets.GetOrCreate(SecretName.InboundWebhookSecret),
        };
    }
}

/// <summary>Settings an admin saves (no secrets).</summary>
public sealed class SettingsUpdateDto
{
    /// <summary>Gets or sets the Seerr URL.</summary>
    public string? SeerrUrl { get; set; }

    /// <summary>Gets or sets the Radarr URL.</summary>
    public string? RadarrUrl { get; set; }

    /// <summary>Gets or sets the Sonarr URL.</summary>
    public string? SonarrUrl { get; set; }

    /// <summary>Gets or sets the SABnzbd URL.</summary>
    public string? SabnzbdUrl { get; set; }

    /// <summary>Gets or sets the qBittorrent URL.</summary>
    public string? QbittorrentUrl { get; set; }

    /// <summary>Gets or sets the qBittorrent user name.</summary>
    public string? QbittorrentUsername { get; set; }

    /// <summary>Gets or sets the grace period in seconds.</summary>
    public int? GracePeriodSeconds { get; set; }

    /// <summary>Gets or sets the Ready retention in hours.</summary>
    public int? ReadyRetentionHours { get; set; }

    /// <summary>Gets or sets after how many days without a release a title moves to Not found.</summary>
    public int? NotFoundAfterDays { get; set; }

    /// <summary>Gets or sets a value indicating whether a film without a digital or physical release date gets an estimated digital release.</summary>
    public bool? EstimateDigitalRelease { get; set; }

    /// <summary>Gets or sets how many days after the cinema release the estimated digital release lies.</summary>
    public int? EstimateDigitalAfterDays { get; set; }

    /// <summary>Gets or sets the Radarr address for links.</summary>
    public string? RadarrLinkUrl { get; set; }

    /// <summary>Gets or sets the Sonarr address for links.</summary>
    public string? SonarrLinkUrl { get; set; }

    /// <summary>Gets or sets the SABnzbd address for links.</summary>
    public string? SabnzbdLinkUrl { get; set; }

    /// <summary>Gets or sets the qBittorrent address for links.</summary>
    public string? QbittorrentLinkUrl { get; set; }

    /// <summary>Gets or sets a value indicating whether the requester is notified.</summary>
    public bool? NotifyRequester { get; set; }

    /// <summary>Gets or sets a value indicating whether admins are notified.</summary>
    public bool? NotifyAdmins { get; set; }

    /// <summary>Gets or sets a value indicating whether the home row also shows titles nothing searches for.</summary>
    public bool? ShowNotSearchedInHomeRow { get; set; }

    /// <summary>Gets or sets a value indicating whether a delete in Radarr/Sonarr also deletes the Seerr request.</summary>
    public bool? DeleteSeerrRequestOnArrDelete { get; set; }

    /// <summary>Gets or sets the states the home row leaves out (null: unchanged).</summary>
#pragma warning disable CA1002, CA2227
    public List<string>? HiddenRowStates { get; set; }
#pragma warning restore CA1002, CA2227

    /// <summary>Gets or sets a value indicating whether outbound webhooks carry the requester's name.</summary>
    public bool? WebhookIncludeRequesterName { get; set; }

    /// <summary>Gets or sets the confirmed generic webhook host.</summary>
    public string? GenericWebhookConfirmedHost { get; set; }

    /// <summary>Gets or sets the placeholder root folder.</summary>
    public string? PlaceholderRoot { get; set; }

    /// <summary>Gets or sets the library mappings.</summary>
    public List<LibraryMapping>? LibraryMappings { get; set; }

    /// <summary>Validates and applies the update to a copy of the configuration.</summary>
    /// <param name="current">Current configuration.</param>
    /// <param name="updated">The new configuration.</param>
    /// <returns>Validation errors; empty when valid.</returns>
    public List<string> ApplyTo(PluginConfiguration current, out PluginConfiguration updated)
    {
        ArgumentNullException.ThrowIfNull(current);
        var errors = new List<string>();
        updated = new PluginConfiguration
        {
            SeerrUrl = Url("Seerr", SeerrUrl ?? current.SeerrUrl, errors),
            RadarrUrl = Url("Radarr", RadarrUrl ?? current.RadarrUrl, errors),
            SonarrUrl = Url("Sonarr", SonarrUrl ?? current.SonarrUrl, errors),
            SabnzbdUrl = Url("SABnzbd", SabnzbdUrl ?? current.SabnzbdUrl, errors),
            QbittorrentUrl = Url("qBittorrent", QbittorrentUrl ?? current.QbittorrentUrl, errors),
            QbittorrentUsername = (QbittorrentUsername ?? current.QbittorrentUsername).Trim(),
            GracePeriodSeconds = GracePeriodSeconds ?? current.GracePeriodSeconds,
            ReadyRetentionHours = ReadyRetentionHours ?? current.ReadyRetentionHours,
            NotFoundAfterDays = NotFoundAfterDays ?? current.NotFoundAfterDays,
            EstimateDigitalRelease = EstimateDigitalRelease ?? current.EstimateDigitalRelease,
            EstimateDigitalAfterDays = EstimateDigitalAfterDays ?? current.EstimateDigitalAfterDays,
            RadarrLinkUrl = Url("Radarr link", RadarrLinkUrl ?? current.RadarrLinkUrl, errors),
            SonarrLinkUrl = Url("Sonarr link", SonarrLinkUrl ?? current.SonarrLinkUrl, errors),
            SabnzbdLinkUrl = Url("SABnzbd link", SabnzbdLinkUrl ?? current.SabnzbdLinkUrl, errors),
            QbittorrentLinkUrl = Url("qBittorrent link", QbittorrentLinkUrl ?? current.QbittorrentLinkUrl, errors),
            NotifyRequester = NotifyRequester ?? current.NotifyRequester,
            NotifyAdmins = NotifyAdmins ?? current.NotifyAdmins,
            ShowNotSearchedInHomeRow = ShowNotSearchedInHomeRow ?? current.ShowNotSearchedInHomeRow,
            DeleteSeerrRequestOnArrDelete = DeleteSeerrRequestOnArrDelete ?? current.DeleteSeerrRequestOnArrDelete,
            HiddenRowStates = [.. RowStates.Normalize(HiddenRowStates ?? current.HiddenRowStates)],
            WebhookIncludeRequesterName = WebhookIncludeRequesterName ?? current.WebhookIncludeRequesterName,
            GenericWebhookConfirmedHost = (GenericWebhookConfirmedHost ?? current.GenericWebhookConfirmedHost).Trim().ToLowerInvariant(),
            PlaceholderRoot = (PlaceholderRoot ?? current.PlaceholderRoot).Trim(),
            LibraryMappings = LibraryMappings ?? current.LibraryMappings,
        };

        if (updated.GracePeriodSeconds is < 0 or > 3600)
        {
            errors.Add("Grace period must be between 0 and 3600 seconds.");
        }

        if (updated.NotFoundAfterDays is < 1 or > 365)
        {
            errors.Add("Not found after must be between 1 and 365 days.");
        }

        if (updated.EstimateDigitalAfterDays is < 1 or > 365)
        {
            errors.Add("Digital release estimate must be between 1 and 365 days after the cinema release.");
        }

        if (updated.ReadyRetentionHours is < 1 or > 720)
        {
            errors.Add("Ready retention must be between 1 and 720 hours.");
        }

        if (updated.PlaceholderRoot.Length > 0 && !Path.IsPathFullyQualified(updated.PlaceholderRoot))
        {
            errors.Add("The placeholder folder must be an absolute path.");
        }
        else if (updated.PlaceholderRoot.Length > 0)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(updated.PlaceholderRoot));
            if (root.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries).Length < 2)
            {
                errors.Add("The placeholder folder must be a dedicated folder at least two levels deep, for example /data/placeholders.");
            }

            foreach (var media in updated.LibraryMappings.Select(m => m.JellyfinPath).Where(p => Path.IsPathFullyQualified(p ?? string.Empty)))
            {
                if (Placeholders.LibraryIndex.IsUnder(root, media) || Placeholders.LibraryIndex.IsUnder(media, root))
                {
                    errors.Add("The placeholder folder must not be inside a media folder, and no media folder may be inside it.");
                    break;
                }
            }
        }

        foreach (var m in updated.LibraryMappings)
        {
            if (m.Source is not ("radarr" or "sonarr") || string.IsNullOrWhiteSpace(m.RootFolder) || string.IsNullOrWhiteSpace(m.LibraryName)
                || !Path.IsPathFullyQualified(m.JellyfinPath ?? string.Empty))
            {
                errors.Add("Each library mapping needs radarr/sonarr, a root folder, a library and the folder's absolute path in Jellyfin.");
                break;
            }
        }

        return errors;
    }

    private static string Url(string name, string value, List<string> errors)
    {
        var normalized = ServiceHttp.NormalizeBaseUrl(value);
        if (normalized is null)
        {
            errors.Add(name + " URL must be an http(s) address without user name, query or fragment.");
            return string.Empty;
        }

        return normalized;
    }
}

/// <summary>A secret value sent by the settings page.</summary>
public sealed class SecretValueDto
{
    /// <summary>Gets or sets the value.</summary>
    public string? Value { get; set; }
}

#pragma warning restore CA1002, CA2227
