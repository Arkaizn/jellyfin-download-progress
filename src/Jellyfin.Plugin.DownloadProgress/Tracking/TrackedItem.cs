namespace Jellyfin.Plugin.DownloadProgress.Tracking;

#pragma warning disable CA1002, CA2227 // simple data carriers, rebuilt every cycle

/// <summary>A film or a show season the plugin follows. Rebuilt from the services on every cycle.</summary>
public sealed class TrackedItem
{
    /// <summary>Gets or sets the stable key: <c>movie:{tmdb}</c> or <c>tv:{tvdb}:s{n}</c>.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets whether this is a film (else a season).</summary>
    public bool IsMovie { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the year.</summary>
    public int? Year { get; set; }

    /// <summary>Gets or sets the title's slug in Radarr/Sonarr (its page address there).</summary>
    public string? ArrSlug { get; set; }

    /// <summary>Gets or sets the public TMDB poster path.</summary>
    public string? PosterPath { get; set; }

    /// <summary>Gets or sets the plot.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the movie or series folder as the arr app sees it.</summary>
    public string? ArrPath { get; set; }

    /// <summary>Gets or sets the season number (shows).</summary>
    public int? SeasonNumber { get; set; }

    /// <summary>Gets or sets the TMDB id.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets the TVDB id.</summary>
    public int? TvdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the Radarr movie id or Sonarr series id.</summary>
    public int? ArrId { get; set; }

    /// <summary>Gets or sets the Radarr/Sonarr root folder (as the arr app sees it).</summary>
    public string? RootFolder { get; set; }

    /// <summary>Gets or sets the arr quality profile.</summary>
    public int? QualityProfileId { get; set; }

    /// <summary>Gets or sets whether this is a Sonarr anime series.</summary>
    public bool IsAnime { get; set; }

    /// <summary>Gets or sets whether it came only from Radarr/Sonarr (no Seerr request).</summary>
    public bool ArrOnly { get; set; }

    /// <summary>Gets or sets whether the title already exists in the library (upgrade or new episodes): no placeholder.</summary>
    public bool AlreadyInLibrary { get; set; }

    /// <summary>Gets or sets the Seerr request ids.</summary>
    public List<int> SeerrRequestIds { get; set; } = [];

    /// <summary>Gets or sets the requesters (one card, several owners).</summary>
    public List<Requester> Requesters { get; set; } = [];

    /// <summary>Gets or sets the step.</summary>
    public Step Step { get; set; }

    /// <summary>Gets or sets the attention reason.</summary>
    public AttentionReason Attention { get; set; }

    /// <summary>Gets or sets the raw reason from the service (admin only).</summary>
    public string? AttentionDetail { get; set; }

    /// <summary>Gets or sets whether the download client reports the download as stalled (qBittorrent: no peers).</summary>
    public bool Stalled { get; set; }

    /// <summary>Gets or sets whether the downloaded bytes have not grown for a while although it is downloading.</summary>
    public bool NoProgress { get; set; }

    /// <summary>Gets or sets the progress of the current step, 0..1.</summary>
    public double Progress { get; set; }

    /// <summary>Gets or sets the total download size in bytes.</summary>
    public long TotalBytes { get; set; }

    /// <summary>Gets or sets the bytes left.</summary>
    public long LeftBytes { get; set; }

    /// <summary>Gets or sets the download time left.</summary>
    public TimeSpan? Eta { get; set; }

    /// <summary>Gets or sets whether the progress comes from the arr queue only (about once a minute).</summary>
    public bool SlowUpdates { get; set; }

    /// <summary>Gets or sets the downloads behind this card.</summary>
    public List<DownloadRef> Downloads { get; set; } = [];

    /// <summary>Gets or sets the episodes of a season card.</summary>
    public List<EpisodeState> Episodes { get; set; } = [];

    /// <summary>Gets or sets the expected release date, when known and still ahead. Films: the digital, else physical release (or an estimate), never the cinema date.</summary>
    public DateTimeOffset? ExpectedRelease { get; set; }

    /// <summary>Gets or sets what <see cref="ExpectedRelease"/> of a film is (see <see cref="ReleaseKinds"/>); empty for series and without a date.</summary>
    public string? ExpectedReleaseKind { get; set; }

    /// <summary>Gets or sets a film's cinema date, past or future, while it is not out digitally or physically.</summary>
    public DateTimeOffset? CinemaRelease { get; set; }

    /// <summary>Gets or sets since when Radarr/Sonarr have been searching for it without a release (released and added).</summary>
    public DateTimeOffset? SearchingSince { get; set; }

    /// <summary>Gets or sets the admin's "search again at" date.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    /// <summary>Gets or sets when it became ready.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Gets or sets the real Jellyfin item, once found.</summary>
    public Guid? JellyfinItemId { get; set; }

    /// <summary>Gets or sets the Jellyfin items whose posters carry this card's bar: the placeholder's items and the
    /// real title when it is already in the library (upgrades, new seasons of known shows).</summary>
    public List<Guid> BarItemIds { get; set; } = [];

    /// <summary>Gets or sets the real film or series in Jellyfin (never a placeholder), when there is one.</summary>
    public Guid? LibraryItemId { get; set; }

    /// <summary>Gets or sets the placeholder folder, when one exists.</summary>
    public string? PlaceholderPath { get; set; }

    /// <summary>Gets or sets when the plugin first saw it.</summary>
    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>Gets a value indicating whether Radarr/Sonarr will not search for it (a lasting setup state, not a live problem).</summary>
    public bool NotSearched => Attention is AttentionReason.NotInArr or AttentionReason.NotMonitored or AttentionReason.Missing;

    /// <summary>Gets a value indicating whether it searched longer than the "not found" setting without a release.</summary>
    public bool NotFound => Attention == AttentionReason.NoReleaseFound && Step == Step.Searching;

    /// <summary>Gets the tab. Searching titles, also past "not found", are on Active; what waits for an admin is on Requested.</summary>
    public Tab Tab => NotSearched
        ? Tab.Requested
        : Attention != AttentionReason.None && Step < Step.Ready
        ? Tab.Active
        : Step switch
        {
            Step.PendingApproval => Tab.Requested,
            Step.WaitingForRelease => Tab.Waiting,
            Step.Ready => Tab.Ready,
            _ => Tab.Active,
        };
}

/// <summary>A requester.</summary>
/// <param name="JellyfinUserId">Linked Jellyfin user, if any.</param>
/// <param name="DisplayName">Seerr display name (admins only).</param>
public sealed record Requester(Guid? JellyfinUserId, string? DisplayName);

/// <summary>One download behind a card (admin details included; the projection strips them).</summary>
/// <param name="DownloadId">Client id.</param>
/// <param name="Client">Client, when it is one the plugin reads.</param>
/// <param name="ClientName">Client name as the arr app calls it.</param>
/// <param name="QueueIds">Arr queue ids (for removal).</param>
/// <param name="ReleaseTitle">Release name.</param>
/// <param name="Indexer">Indexer.</param>
/// <param name="Protocol">usenet or torrent.</param>
/// <param name="ClientId">The id exactly as the arr app stores it (client actions need the original case).</param>
public sealed record DownloadRef(
    string DownloadId,
    ClientKind? Client,
    string? ClientName,
    IReadOnlyList<long> QueueIds,
    string? ReleaseTitle,
    string? Indexer,
    string? Protocol,
    string ClientId);

/// <summary>One episode on a season card. Never "missing": only requested and further.</summary>
/// <param name="EpisodeNumber">Episode number.</param>
/// <param name="Title">Episode title.</param>
/// <param name="Step">Its step.</param>
/// <param name="Progress">Progress 0..1.</param>
/// <param name="AirDate">Air date.</param>
public sealed record EpisodeState(int EpisodeNumber, string? Title, Step Step, double Progress, DateTimeOffset? AirDate);

/// <summary>What a film's expected release date is.</summary>
public static class ReleaseKinds
{
    /// <summary>The digital release.</summary>
    public const string Digital = "Digital";

    /// <summary>The physical release.</summary>
    public const string Physical = "Physical";

    /// <summary>Estimated from the cinema date.</summary>
    public const string Estimated = "Estimated";
}
