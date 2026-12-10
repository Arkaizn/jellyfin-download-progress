namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Finds real (non-placeholder, playable) items in Jellyfin by provider id.</summary>
public interface IJellyfinIndex
{
    /// <summary>
    /// Looks up films by TMDB id and series (with their episodes) by TVDB id. Keys follow <see cref="ItemKeys"/>:
    /// movie keys, series keys and episode keys. Items under the placeholder folder never count.
    /// </summary>
    /// <param name="movieTmdbIds">TMDB ids of films.</param>
    /// <param name="seriesTvdbIds">TVDB ids of series.</param>
    /// <returns>Found items by key.</returns>
    IReadOnlyDictionary<string, Guid> Find(IReadOnlyCollection<int> movieTmdbIds, IReadOnlyCollection<int> seriesTvdbIds);
}
