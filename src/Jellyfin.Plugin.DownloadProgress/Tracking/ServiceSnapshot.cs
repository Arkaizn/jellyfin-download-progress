using Jellyfin.Plugin.DownloadProgress.Clients.Models;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

#pragma warning disable CA2227 // assembled by the gatherer, read by the reconciler

/// <summary>Everything one cycle read from the services. A service that did not answer is marked, with its last good data kept.</summary>
public sealed class ServiceSnapshot
{
    /// <summary>Gets or sets when it was taken.</summary>
    public DateTimeOffset Now { get; set; }

    /// <summary>Gets or sets the open Seerr requests (pending, approved, or completed recently).</summary>
    public IReadOnlyList<SeerrRequest> Requests { get; set; } = [];

    /// <summary>Gets or sets Radarr movies by id (those requested or in the queue).</summary>
    public IReadOnlyDictionary<int, RadarrMovie> Movies { get; set; } = new Dictionary<int, RadarrMovie>();

    /// <summary>Gets or sets Sonarr series by id.</summary>
    public IReadOnlyDictionary<int, SonarrSeries> Series { get; set; } = new Dictionary<int, SonarrSeries>();

    /// <summary>Gets or sets Sonarr episodes by series id.</summary>
    public IReadOnlyDictionary<int, IReadOnlyList<SonarrEpisode>> Episodes { get; set; } = new Dictionary<int, IReadOnlyList<SonarrEpisode>>();

    /// <summary>Gets or sets the Radarr queue.</summary>
    public IReadOnlyList<ArrQueueRecord> RadarrQueue { get; set; } = [];

    /// <summary>Gets or sets the Sonarr queue.</summary>
    public IReadOnlyList<ArrQueueRecord> SonarrQueue { get; set; } = [];

    /// <summary>
    /// Gets or sets the item keys Radarr/Sonarr grabbed recently (their history). A grab that finished before any
    /// read saw it in the queue is still a download to follow, not old content.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset> RecentGrabs { get; set; } = new Dictionary<string, DateTimeOffset>();

    /// <summary>Gets the items whose latest download failed since the last read (key → download id), also when
    /// Radarr/Sonarr removed the download before any read saw it fail.</summary>
    public IReadOnlyDictionary<string, string> RecentFailures { get; set; } = new Dictionary<string, string>();

    /// <summary>Gets or sets the download client jobs by upper-case download id.</summary>
    public IReadOnlyDictionary<string, ClientDownload> Jobs { get; set; } = new Dictionary<string, ClientDownload>();

    /// <summary>Gets or sets the real (non-placeholder) Jellyfin items found: key → item id.</summary>
    public IReadOnlyDictionary<string, Guid> InJellyfin { get; set; } = new Dictionary<string, Guid>();

    /// <summary>Gets or sets title, year and poster by movie key or series key (<c>tv:{tvdb}</c>).</summary>
    public IReadOnlyDictionary<string, TitleInfo> Titles { get; set; } = new Dictionary<string, TitleInfo>();

    /// <summary>Gets or sets the services that did not answer this cycle.</summary>
    public ISet<string> Unavailable { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Gets or sets the services whose read failed in this cycle, shown as unreachable or not yet.</summary>
    public ISet<string> FailedReads { get; set; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Gets or sets the arr apps read successfully at least once: only then does "not there" mean something.</summary>
    public ISet<string> ArrRead { get; set; } = new HashSet<string>(StringComparer.Ordinal);
}

/// <summary>Display data for a title, from Seerr (TMDB) or the arr app.</summary>
/// <param name="Title">Title.</param>
/// <param name="Year">Year.</param>
/// <param name="PosterPath">TMDB poster path (for example /abc.jpg), public.</param>
/// <param name="ReleaseDate">A film's cinema release, when known (series: none).</param>
/// <param name="Overview">Plot (for the placeholder NFO).</param>
/// <param name="Digital">A film's digital release, when known.</param>
/// <param name="Physical">A film's physical release, when known.</param>
public sealed record TitleInfo(string Title, int? Year, string? PosterPath, DateTimeOffset? ReleaseDate, string? Overview = null, DateTimeOffset? Digital = null, DateTimeOffset? Physical = null);

/// <summary>Names used in <see cref="ServiceSnapshot.Unavailable"/>.</summary>
public static class ServiceNames
{
    /// <summary>Seerr.</summary>
    public const string Seerr = "Seerr";

    /// <summary>Radarr.</summary>
    public const string Radarr = "Radarr";

    /// <summary>Sonarr.</summary>
    public const string Sonarr = "Sonarr";

    /// <summary>SABnzbd.</summary>
    public const string Sabnzbd = "SABnzbd";

    /// <summary>qBittorrent.</summary>
    public const string QBittorrent = "qBittorrent";
}

/// <summary>Item keys.</summary>
public static class ItemKeys
{
    /// <summary>Key of a film.</summary>
    /// <param name="tmdbId">TMDB id.</param>
    /// <returns>Key.</returns>
    public static string Movie(int tmdbId) => FormattableString.Invariant($"movie:{tmdbId}");

    /// <summary>Key of a season.</summary>
    /// <param name="tvdbId">TVDB id.</param>
    /// <param name="season">Season number.</param>
    /// <returns>Key.</returns>
    public static string Season(int tvdbId, int season) => FormattableString.Invariant($"tv:{tvdbId}:s{season}");

    /// <summary>Key of a series (for "already in the library" and titles).</summary>
    /// <param name="tvdbId">TVDB id.</param>
    /// <returns>Key.</returns>
    public static string Series(int tvdbId) => FormattableString.Invariant($"tv:{tvdbId}");

    /// <summary>Key of an episode (for "playable in Jellyfin").</summary>
    /// <param name="tvdbId">TVDB id.</param>
    /// <param name="season">Season.</param>
    /// <param name="episode">Episode.</param>
    /// <returns>Key.</returns>
    public static string Episode(int tvdbId, int season, int episode) => FormattableString.Invariant($"tv:{tvdbId}:s{season}e{episode}");

    /// <summary>Reads a film key back.</summary>
    /// <param name="key">Key.</param>
    /// <param name="tmdbId">TMDB id.</param>
    /// <returns>True for a film key.</returns>
    public static bool TryParseMovie(string key, out int tmdbId)
    {
        tmdbId = 0;
        return key is not null && key.StartsWith("movie:", StringComparison.Ordinal)
            && int.TryParse(key.AsSpan(6), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out tmdbId);
    }

    /// <summary>Reads a season key back.</summary>
    /// <param name="key">Key.</param>
    /// <param name="tvdbId">TVDB id.</param>
    /// <param name="season">Season number.</param>
    /// <returns>True for a season key.</returns>
    public static bool TryParseSeason(string key, out int tvdbId, out int season)
    {
        tvdbId = 0;
        season = 0;
        if (key is null || !key.StartsWith("tv:", StringComparison.Ordinal))
        {
            return false;
        }

        var parts = key[3..].Split(":s");
        return parts.Length == 2
            && int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out tvdbId)
            && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out season);
    }
}
