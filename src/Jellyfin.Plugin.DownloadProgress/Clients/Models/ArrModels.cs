namespace Jellyfin.Plugin.DownloadProgress.Clients.Models;

#pragma warning disable CA1002, CA2227 // plain DTOs mirroring the Radarr/Sonarr v3 API

/// <summary>A page of the Radarr/Sonarr queue.</summary>
public sealed class ArrQueuePage
{
    /// <summary>Gets or sets the total number of records.</summary>
    public int TotalRecords { get; set; }

    /// <summary>Gets or sets the records.</summary>
    public List<ArrQueueRecord> Records { get; set; } = [];
}

/// <summary>One queue record (Sonarr: one per episode, so a season pack gives several with one download id).</summary>
public sealed class ArrQueueRecord
{
    /// <summary>Gets or sets the queue id (for removal).</summary>
    public long Id { get; set; }

    /// <summary>Gets or sets the Radarr movie id.</summary>
    public int? MovieId { get; set; }

    /// <summary>Gets or sets the Sonarr series id.</summary>
    public int? SeriesId { get; set; }

    /// <summary>Gets or sets the Sonarr episode id.</summary>
    public int? EpisodeId { get; set; }

    /// <summary>Gets or sets the season number.</summary>
    public int? SeasonNumber { get; set; }

    /// <summary>Gets or sets the release title (admin only).</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the size in bytes.</summary>
    public double Size { get; set; }

    /// <summary>Gets or sets the bytes left.</summary>
    public double Sizeleft { get; set; }

    /// <summary>Gets or sets the time left, "hh:mm:ss" or "d.hh:mm:ss".</summary>
    public string? Timeleft { get; set; }

    /// <summary>Gets or sets the queue status (downloading, paused, completed, warning, failed, queued, delay...).</summary>
    public string? Status { get; set; }

    /// <summary>Gets or sets ok, warning or error.</summary>
    public string? TrackedDownloadStatus { get; set; }

    /// <summary>Gets or sets downloading, importBlocked, importPending, importing, imported, failedPending, failed, ignored.</summary>
    public string? TrackedDownloadState { get; set; }

    /// <summary>Gets or sets the status messages (admin only).</summary>
    public List<ArrStatusMessage> StatusMessages { get; set; } = [];

    /// <summary>Gets or sets the error message (admin only).</summary>
    public string? ErrorMessage { get; set; }

    /// <summary>Gets or sets the download id (SABnzbd nzo_id, or the torrent hash in upper case).</summary>
    public string? DownloadId { get; set; }

    /// <summary>Gets or sets usenet or torrent.</summary>
    public string? Protocol { get; set; }

    /// <summary>Gets or sets the download client's name as set in the arr app (admin only).</summary>
    public string? DownloadClient { get; set; }

    /// <summary>Gets or sets the indexer name (admin only).</summary>
    public string? Indexer { get; set; }

    /// <summary>Gets or sets when it was added.</summary>
    public DateTimeOffset? Added { get; set; }

    /// <summary>Gets or sets the movie (Radarr, with includeMovie=true).</summary>
    public RadarrMovie? Movie { get; set; }

    /// <summary>Gets or sets the series (Sonarr, with includeSeries=true).</summary>
    public SonarrSeries? Series { get; set; }

    /// <summary>Gets or sets the episode (Sonarr, with includeEpisode=true).</summary>
    public SonarrEpisode? Episode { get; set; }
}

/// <summary>One Radarr/Sonarr history entry (only "grabbed" events are read).</summary>
public sealed class ArrHistoryRecord
{
    /// <summary>Gets or sets the Radarr movie id.</summary>
    public int? MovieId { get; set; }

    /// <summary>Gets or sets the Sonarr series id.</summary>
    public int? SeriesId { get; set; }

    /// <summary>Gets or sets the event type.</summary>
    public string? EventType { get; set; }

    /// <summary>Gets or sets when it happened.</summary>
    public DateTimeOffset Date { get; set; }

    /// <summary>Gets or sets the download client's id for the release (nzo_id or hash).</summary>
    public string? DownloadId { get; set; }

    /// <summary>Gets or sets the movie (includeMovie).</summary>
    public RadarrMovie? Movie { get; set; }

    /// <summary>Gets or sets the series (includeSeries).</summary>
    public SonarrSeries? Series { get; set; }

    /// <summary>Gets or sets the episode (includeEpisode).</summary>
    public SonarrEpisode? Episode { get; set; }
}

/// <summary>A queue status message.</summary>
public sealed class ArrStatusMessage
{
    /// <summary>Gets or sets the title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the messages.</summary>
    public List<string> Messages { get; set; } = [];
}

/// <summary>A Radarr movie.</summary>
public sealed class RadarrMovie
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the URL slug of its page in the app.</summary>
    public string? TitleSlug { get; set; }

    /// <summary>Gets or sets when it was added to the app (searching starts then).</summary>
    public DateTimeOffset? Added { get; set; }

    /// <summary>Gets or sets the year.</summary>
    public int Year { get; set; }

    /// <summary>Gets or sets the TMDB id.</summary>
    public int TmdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets whether a file is imported.</summary>
    public bool HasFile { get; set; }

    /// <summary>Gets or sets whether Radarr considers it released (minimum availability).</summary>
    public bool IsAvailable { get; set; }

    /// <summary>Gets or sets when Radarr last searched for it; null when it never did.</summary>
    public DateTimeOffset? LastSearchTime { get; set; }

    /// <summary>Gets or sets whether it is monitored.</summary>
    public bool Monitored { get; set; } = true;

    /// <summary>Gets or sets the root folder.</summary>
    public string? RootFolderPath { get; set; }

    /// <summary>Gets or sets the movie folder.</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets the quality profile.</summary>
    public int QualityProfileId { get; set; }

    /// <summary>Gets or sets the cinema release.</summary>
    public DateTimeOffset? InCinemas { get; set; }

    /// <summary>Gets or sets the digital release.</summary>
    public DateTimeOffset? DigitalRelease { get; set; }

    /// <summary>Gets or sets the physical release.</summary>
    public DateTimeOffset? PhysicalRelease { get; set; }
}

/// <summary>A Sonarr series.</summary>
public sealed class SonarrSeries
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the URL slug of its page in the app.</summary>
    public string? TitleSlug { get; set; }

    /// <summary>Gets or sets when it was added to the app (searching starts then).</summary>
    public DateTimeOffset? Added { get; set; }

    /// <summary>Gets or sets the year.</summary>
    public int Year { get; set; }

    /// <summary>Gets or sets the TVDB id.</summary>
    public int TvdbId { get; set; }

    /// <summary>Gets or sets the TMDB id.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the root folder.</summary>
    public string? RootFolderPath { get; set; }

    /// <summary>Gets or sets the series folder.</summary>
    public string? Path { get; set; }

    /// <summary>Gets or sets the quality profile.</summary>
    public int QualityProfileId { get; set; }

    /// <summary>Gets or sets anime, daily or standard.</summary>
    public string? SeriesType { get; set; }

    /// <summary>Gets or sets whether the series is monitored.</summary>
    public bool Monitored { get; set; } = true;

    /// <summary>Gets or sets the seasons Sonarr knows (empty when not read).</summary>
    public IReadOnlyList<SonarrSeason> Seasons { get; set; } = [];
}

/// <summary>A season as Sonarr lists it on the series.</summary>
public sealed class SonarrSeason
{
    /// <summary>Gets or sets the season number.</summary>
    public int SeasonNumber { get; set; }

    /// <summary>Gets or sets whether the season is monitored.</summary>
    public bool Monitored { get; set; } = true;
}

/// <summary>A Sonarr episode.</summary>
public sealed class SonarrEpisode
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the series id.</summary>
    public int SeriesId { get; set; }

    /// <summary>Gets or sets the season.</summary>
    public int SeasonNumber { get; set; }

    /// <summary>Gets or sets the episode number.</summary>
    public int EpisodeNumber { get; set; }

    /// <summary>Gets or sets the episode title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the air date (UTC).</summary>
    public DateTimeOffset? AirDateUtc { get; set; }

    /// <summary>Gets or sets whether a file is imported.</summary>
    public bool HasFile { get; set; }

    /// <summary>Gets or sets whether it is monitored.</summary>
    public bool Monitored { get; set; }

    /// <summary>Gets or sets when Sonarr last searched for this episode; null when it never did.</summary>
    public DateTimeOffset? LastSearchTime { get; set; }
}

/// <summary>A Radarr/Sonarr root folder.</summary>
public sealed class ArrRootFolder
{
    /// <summary>Gets or sets the path as the arr app sees it.</summary>
    public string Path { get; set; } = string.Empty;
}

/// <summary>A Radarr/Sonarr quality profile.</summary>
public sealed class ArrQualityProfile
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;
}
