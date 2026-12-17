using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Clients.Models;

#pragma warning disable CA1002, CA2227, CA1056 // plain DTOs mirroring the Seerr API

/// <summary>Seerr request status (<c>MediaRequestStatus</c>).</summary>
public enum SeerrRequestStatus
{
    /// <summary>Unknown.</summary>
    Unknown = 0,

    /// <summary>Waiting for approval.</summary>
    Pending = 1,

    /// <summary>Approved.</summary>
    Approved = 2,

    /// <summary>Declined.</summary>
    Declined = 3,

    /// <summary>Failed to send to Radarr/Sonarr.</summary>
    Failed = 4,

    /// <summary>Completed.</summary>
    Completed = 5,
}

/// <summary>Seerr media status (<c>MediaStatus</c>).</summary>
public enum SeerrMediaStatus
{
    /// <summary>Unknown.</summary>
    Unknown = 1,

    /// <summary>Pending.</summary>
    Pending = 2,

    /// <summary>Processing.</summary>
    Processing = 3,

    /// <summary>Partly available.</summary>
    PartiallyAvailable = 4,

    /// <summary>Available.</summary>
    Available = 5,

    /// <summary>Blocklisted in Seerr.</summary>
    Blocklisted = 6,

    /// <summary>Deleted.</summary>
    Deleted = 7,
}

/// <summary>A page of Seerr requests.</summary>
public sealed class SeerrRequestPage
{
    /// <summary>Gets or sets the requests.</summary>
    public List<SeerrRequest> Results { get; set; } = [];

    /// <summary>Gets or sets paging info.</summary>
    public SeerrPageInfo? PageInfo { get; set; }
}

/// <summary>Paging info.</summary>
public sealed class SeerrPageInfo
{
    /// <summary>Gets or sets the number of pages.</summary>
    public int Pages { get; set; }

    /// <summary>Gets or sets the total.</summary>
    public int Results { get; set; }
}

/// <summary>One Seerr request.</summary>
public sealed class SeerrRequest
{
    /// <summary>Gets or sets the id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the status.</summary>
    public SeerrRequestStatus Status { get; set; }

    /// <summary>Gets or sets "movie" or "tv".</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Gets or sets whether it is a 4K request (ignored in v1).</summary>
    public bool Is4k { get; set; }

    /// <summary>Gets or sets when it was created.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Gets or sets the media.</summary>
    public SeerrMedia? Media { get; set; }

    /// <summary>Gets or sets the requested seasons (tv).</summary>
    public List<SeerrSeason> Seasons { get; set; } = [];

    /// <summary>Gets or sets the requester.</summary>
    public SeerrUser? RequestedBy { get; set; }
}

/// <summary>The media a request is for. Note: <c>serviceUrl</c> (an internal address) is deliberately not mapped.</summary>
public sealed class SeerrMedia
{
    /// <summary>Gets or sets the Seerr media id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets "movie" or "tv".</summary>
    public string MediaType { get; set; } = string.Empty;

    /// <summary>Gets or sets the TMDB id.</summary>
    public int? TmdbId { get; set; }

    /// <summary>Gets or sets the TVDB id.</summary>
    public int? TvdbId { get; set; }

    /// <summary>Gets or sets the IMDb id.</summary>
    public string? ImdbId { get; set; }

    /// <summary>Gets or sets the status.</summary>
    public SeerrMediaStatus Status { get; set; }

    /// <summary>Gets or sets the Radarr movie / Sonarr series id.</summary>
    public int? ExternalServiceId { get; set; }

    /// <summary>Gets or sets the Jellyfin item id once available.</summary>
    public string? JellyfinMediaId { get; set; }
}

/// <summary>A requested season.</summary>
public sealed class SeerrSeason
{
    /// <summary>Gets or sets the season number.</summary>
    public int SeasonNumber { get; set; }

    /// <summary>Gets or sets the status.</summary>
    public SeerrRequestStatus Status { get; set; }
}

/// <summary>A Seerr user.</summary>
public sealed class SeerrUser
{
    /// <summary>Gets or sets the Seerr user id.</summary>
    public int Id { get; set; }

    /// <summary>Gets or sets the linked Jellyfin user id (32 hex characters, no dashes), if linked.</summary>
    public string? JellyfinUserId { get; set; }

    /// <summary>Gets or sets the display name.</summary>
    public string? DisplayName { get; set; }
}

/// <summary>Seerr movie details (TMDB data through Seerr).</summary>
public sealed class SeerrMovieDetails
{
    /// <summary>Gets or sets the title.</summary>
    public string? Title { get; set; }

    /// <summary>Gets or sets the release date (yyyy-mm-dd).</summary>
    public string? ReleaseDate { get; set; }

    /// <summary>Gets or sets the TMDB poster path.</summary>
    public string? PosterPath { get; set; }

    /// <summary>Gets or sets the plot.</summary>
    public string? Overview { get; set; }

    /// <summary>Gets or sets the release dates per country and kind (TMDB).</summary>
    public SeerrReleases? Releases { get; set; }
}

/// <summary>Release dates of a film per country.</summary>
public sealed class SeerrReleases
{
    /// <summary>Gets or sets the countries.</summary>
    public List<SeerrCountryReleases> Results { get; set; } = [];
}

/// <summary>Release dates of a film in one country.</summary>
public sealed class SeerrCountryReleases
{
    /// <summary>Gets or sets the country code (for example US).</summary>
    [JsonPropertyName("iso_3166_1")]
    public string? Country { get; set; }

    /// <summary>Gets or sets the dates.</summary>
    [JsonPropertyName("release_dates")]
    public List<SeerrReleaseDate> ReleaseDates { get; set; } = [];
}

/// <summary>One release date of a film.</summary>
public sealed class SeerrReleaseDate
{
    /// <summary>TMDB release type: in cinemas.</summary>
    public const int Theatrical = 3;

    /// <summary>TMDB release type: digital.</summary>
    public const int Digital = 4;

    /// <summary>TMDB release type: physical.</summary>
    public const int Physical = 5;

    /// <summary>Gets or sets the TMDB release type (1 premiere, 2 limited cinema, 3 cinema, 4 digital, 5 physical, 6 TV).</summary>
    public int Type { get; set; }

    /// <summary>Gets or sets the date.</summary>
    [JsonPropertyName("release_date")]
    public string? ReleaseDate { get; set; }
}

/// <summary>Seerr series details.</summary>
public sealed class SeerrTvDetails
{
    /// <summary>Gets or sets the name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the first air date (yyyy-mm-dd).</summary>
    public string? FirstAirDate { get; set; }

    /// <summary>Gets or sets the TMDB poster path.</summary>
    public string? PosterPath { get; set; }

    /// <summary>Gets or sets the plot.</summary>
    public string? Overview { get; set; }
}
