using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Api;

#pragma warning disable CA1002, CA2227, CA1056 // response DTOs

/// <summary>The Downloads page data for one user.</summary>
public sealed class DownloadsResponse
{
    /// <summary>Gets or sets the state version (also the ETag).</summary>
    public long Version { get; set; }

    /// <summary>Gets or sets whether the caller is an admin (shows action buttons; the server checks again).</summary>
    public bool IsAdmin { get; set; }

    /// <summary>Gets or sets the services not answering (admins: names; users: only whether any).</summary>
    public List<string> Unavailable { get; set; } = [];

    /// <summary>Gets or sets whether the "On its way" home row also shows titles nothing searches for.</summary>
    public bool RowShowsNotSearched { get; set; }

    /// <summary>Gets or sets the address of a calendar page in Jellyfin (Jellyfin Enhanced's), or null when there is none.</summary>
    public string? CalendarUrl { get; set; }

    /// <summary>Gets or sets the states the home row leaves out.</summary>
#pragma warning disable CA1002, CA2227
    public List<string> RowHidden { get; set; } = [];
#pragma warning restore CA1002, CA2227

    /// <summary>Gets or sets the cards, the caller's own first.</summary>
    public List<CardDto> Items { get; set; } = [];
}

/// <summary>One card. Fields marked admin-only are null for everyone else.</summary>
public sealed class CardDto
{
    /// <summary>Gets or sets the key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets the real film or series already in Jellyfin (never a placeholder), for the card's Jellyfin link.</summary>
    public Guid? LibraryItemId { get; set; }

    /// <summary>Gets or sets, for admins, where bringing an imported title into Jellyfin stands (null otherwise).</summary>
    public ScanDto? Scan { get; set; }

    /// <summary>Gets or sets "movie" or "season".</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the season number.</summary>
    public int? Season { get; set; }

    /// <summary>Gets or sets the public TMDB poster URL.</summary>
    public string? PosterUrl { get; set; }

    /// <summary>Gets or sets the real Jellyfin item (Play), once ready.</summary>
    public Guid? ItemId { get; set; }

    /// <summary>Gets or sets the Jellyfin items whose posters show this card's progress bar.</summary>
    public IReadOnlyList<Guid> BarItemIds { get; set; } = [];

    /// <summary>Gets or sets the tab.</summary>
    public string Tab { get; set; } = string.Empty;

    /// <summary>Gets or sets the step.</summary>
    public string Step { get; set; } = string.Empty;

    /// <summary>Gets or sets the attention reason, if any.</summary>
    public string? Attention { get; set; }

    /// <summary>Gets or sets the service's own reason (admin only).</summary>
    public string? AttentionDetail { get; set; }

    /// <summary>Gets or sets the progress 0..1.</summary>
    public double Progress { get; set; }

    /// <summary>Gets or sets the total size.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Gets or sets the bytes left.</summary>
    public long LeftBytes { get; set; }

    /// <summary>Gets or sets the seconds left.</summary>
    public long? EtaSeconds { get; set; }

    /// <summary>Gets or sets whether updates come about once a minute.</summary>
    public bool SlowUpdates { get; set; }

    /// <summary>Gets or sets whether the torrent has no peers.</summary>
    public bool Stalled { get; set; }

    /// <summary>Gets or sets whether the downloaded bytes have not grown for 30 minutes while downloading.</summary>
    public bool NoProgress { get; set; }

    /// <summary>Gets or sets whether the caller requested it.</summary>
    public bool Mine { get; set; }

    /// <summary>Gets or sets whether the caller's own request went into a library they cannot open (no Jellyfin ids then).</summary>
    public bool NoAccess { get; set; }

    /// <summary>Gets or sets whether it came only from Radarr/Sonarr.</summary>
    public bool ArrOnly { get; set; }

    /// <summary>Gets or sets the requester names (admin only).</summary>
    public List<string>? Requesters { get; set; }

    /// <summary>Gets or sets the season summary.</summary>
    public SeasonSummaryDto? Summary { get; set; }

    /// <summary>Gets or sets the episodes (seasons).</summary>
    public List<EpisodeDto>? Episodes { get; set; }

    /// <summary>Gets or sets the expected release.</summary>
    public DateTimeOffset? ExpectedRelease { get; set; }

    /// <summary>Gets or sets what a film's expected release is: Digital, Physical or Estimated.</summary>
    public string? ExpectedReleaseKind { get; set; }

    /// <summary>Gets or sets a film's cinema date, while it is not out digitally or physically.</summary>
    public DateTimeOffset? CinemaRelease { get; set; }

    /// <summary>Gets or sets since when Radarr/Sonarr have searched without finding a release.</summary>
    public DateTimeOffset? SearchingSince { get; set; }

    /// <summary>Gets or sets the title's page in Radarr/Sonarr (admins only).</summary>
    public string? ArrUrl { get; set; }

    /// <summary>Gets or sets the Radarr/Sonarr queue page while it downloads (admins only).</summary>
    public string? ArrQueueUrl { get; set; }

    /// <summary>Gets or sets the download client's name ("SABnzbd", "qBittorrent") while a download exists (admins only).</summary>
    public string? ClientName { get; set; }

    /// <summary>Gets or sets the download client's web address (admins only).</summary>
    public string? ClientUrl { get; set; }

    /// <summary>Gets or sets the retry date.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    /// <summary>Gets or sets a value indicating whether an admin put the title on hold (no automatic search).</summary>
    public bool OnHold { get; set; }

    /// <summary>Gets or sets when it became ready.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Gets or sets the downloads (admin only).</summary>
    public List<DownloadDto>? Downloads { get; set; }
}

/// <summary>An episode row.</summary>
/// <param name="Number">Episode number.</param>
/// <param name="Title">Title.</param>
/// <param name="State">State name.</param>
/// <param name="Progress">Progress.</param>
public sealed record EpisodeDto(int Number, string? Title, string State, double Progress, DateTimeOffset? AirDate = null);

/// <summary>Admin-only download details.</summary>
/// <param name="Release">Release name.</param>
/// <param name="Indexer">Indexer.</param>
/// <param name="Client">Client name.</param>
/// <param name="Protocol">usenet or torrent.</param>
public sealed record DownloadDto(string? Release, string? Indexer, string? Client, string? Protocol);

/// <summary>Where scanning an imported title's folder in Jellyfin stands (admins only).</summary>
/// <param name="Attempts">Scans so far.</param>
/// <param name="LastAt">Last scan.</param>
/// <param name="NextAt">Next scan.</param>
/// <param name="Folder">The folder as Jellyfin sees it.</param>
/// <param name="Problem">Why it cannot be scanned, or what went wrong.</param>
/// <param name="Running">Whether a scan runs now.</param>
public sealed record ScanDto(int Attempts, DateTimeOffset? LastAt, DateTimeOffset? NextAt, string? Folder, string? Problem, bool Running);
