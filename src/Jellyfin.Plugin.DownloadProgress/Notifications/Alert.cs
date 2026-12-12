using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>What an alert is about.</summary>
public enum AlertKind
{
    /// <summary>A film is playable in Jellyfin.</summary>
    Ready,

    /// <summary>New episodes of a season are playable in Jellyfin.</summary>
    EpisodesReady,

    /// <summary>A card needs attention (admins).</summary>
    Attention,

    /// <summary>A request waits for approval (admins).</summary>
    PendingApproval,
}

/// <summary>One alert, with only the fields any channel may carry (no paths, releases, indexers or addresses).</summary>
/// <param name="Kind">Kind.</param>
/// <param name="Key">Item key.</param>
/// <param name="Title">Title (untrusted text).</param>
/// <param name="Year">Year.</param>
/// <param name="SeasonNumber">Season, for shows.</param>
/// <param name="PosterUrl">Public TMDB poster URL, or null.</param>
/// <param name="JellyfinItemId">Real Jellyfin item, for ready alerts.</param>
/// <param name="Requesters">Requesters (Jellyfin user ids may be null for unlinked Seerr users).</param>
/// <param name="Reason">Attention reason.</param>
/// <param name="Episodes">Episodes newly ready (season alerts).</param>
public sealed record Alert(
    AlertKind Kind,
    string Key,
    string Title,
    int? Year,
    int? SeasonNumber,
    string? PosterUrl,
    Guid? JellyfinItemId,
    IReadOnlyList<Requester> Requesters,
    AttentionReason Reason,
    IReadOnlyList<int> Episodes)
{
    /// <summary>Gets the unreachable service, for outage alerts (internal: never sent as such).</summary>
    public string? Service { get; init; }

    /// <summary>Gets the title with year or season, for messages.</summary>
    public string Name => SeasonNumber is { } s
        ? $"{Title}, season {s}"
        : Year is { } y ? $"{Title} ({y})" : Title;

    /// <summary>Gets the plain-language state, as the spec words it.</summary>
    public string State => Kind switch
    {
        AlertKind.Ready => "ready to watch",
        AlertKind.EpisodesReady => Episodes.Count == 1 ? $"episode {Episodes[0]} ready to watch" : $"{Episodes.Count} new episodes ready to watch",
        AlertKind.PendingApproval => "waiting for approval",
        _ => "needs attention: " + ReasonText(Reason),
    };

    /// <summary>Gets a value indicating whether only admins get this alert.</summary>
    public bool AdminOnly => Kind is AlertKind.Attention or AlertKind.PendingApproval;

    /// <summary>Plain words for a reason (no service details).</summary>
    /// <param name="reason">Reason.</param>
    /// <returns>Text.</returns>
    public static string ReasonText(AttentionReason reason) => reason switch
    {
        AttentionReason.DownloadFailed => "download failed",
        AttentionReason.ImportBlocked => "import failed",
        AttentionReason.NoReleaseFound => "no release found",
        AttentionReason.ClientUnavailable => "download client unreachable",
        AttentionReason.ArrUnavailable => "Radarr or Sonarr unreachable",
        AttentionReason.NotInJellyfin => "imported, but not in Jellyfin yet",
        AttentionReason.NotInArr => "not in Radarr or Sonarr",
        AttentionReason.NotMonitored => "not monitored in Radarr or Sonarr",
        AttentionReason.Missing => "missing in Radarr or Sonarr, never searched",
        _ => "check the Downloads page",
    };
}
