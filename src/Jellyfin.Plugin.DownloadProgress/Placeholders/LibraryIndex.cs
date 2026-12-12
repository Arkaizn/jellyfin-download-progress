using System.Globalization;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary><see cref="IJellyfinIndex"/> over Jellyfin's library. Placeholder items never count as the real one.</summary>
public sealed class LibraryIndex : IJellyfinIndex
{
    private readonly ILibraryManager _library;
    private readonly IConfigProvider _config;

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryIndex"/> class.
    /// </summary>
    /// <param name="library">Library manager.</param>
    /// <param name="config">Configuration.</param>
    public LibraryIndex(ILibraryManager library, IConfigProvider config)
    {
        _library = library;
        _config = config;
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, Guid> Find(IReadOnlyCollection<int> movieTmdbIds, IReadOnlyCollection<int> seriesTvdbIds)
    {
        ArgumentNullException.ThrowIfNull(movieTmdbIds);
        ArgumentNullException.ThrowIfNull(seriesTvdbIds);
        var result = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var root = _config.Current.PlaceholderRoot;

        if (movieTmdbIds.Count > 0)
        {
            var movies = _library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Movie],
#if !JELLYFIN_10_11 // 10.11 has no multi-value provider filter: the loop filters instead
                HasAnyProviderIds = new Dictionary<string, string[]>
                {
                    [MetadataProvider.Tmdb.ToString()] = movieTmdbIds.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray(),
                },
#endif
                IsVirtualItem = false,
            });
            foreach (var m in movies.Where(m => IsReal(m, root)))
            {
                if (int.TryParse(m.GetProviderId(MetadataProvider.Tmdb), NumberStyles.None, CultureInfo.InvariantCulture, out var tmdb) && movieTmdbIds.Contains(tmdb))
                {
                    result.TryAdd(ItemKeys.Movie(tmdb), m.Id);
                }
            }
        }

        if (seriesTvdbIds.Count > 0)
        {
            var series = _library.GetItemList(new InternalItemsQuery
            {
                IncludeItemTypes = [BaseItemKind.Series],
#if !JELLYFIN_10_11 // 10.11 has no multi-value provider filter: the loop filters instead
                HasAnyProviderIds = new Dictionary<string, string[]>
                {
                    [MetadataProvider.Tvdb.ToString()] = seriesTvdbIds.Select(i => i.ToString(CultureInfo.InvariantCulture)).ToArray(),
                },
#endif
            });
            foreach (var s in series.Where(s => IsReal(s, root)))
            {
                if (!int.TryParse(s.GetProviderId(MetadataProvider.Tvdb), NumberStyles.None, CultureInfo.InvariantCulture, out var tvdb) || !seriesTvdbIds.Contains(tvdb))
                {
                    continue;
                }

                result.TryAdd(ItemKeys.Series(tvdb), s.Id);
                var episodes = _library.GetItemList(new InternalItemsQuery
                {
                    IncludeItemTypes = [BaseItemKind.Episode],
                    AncestorIds = [s.Id],
                    IsVirtualItem = false,
                });
                foreach (var e in episodes.OfType<Episode>().Where(e => IsReal(e, root)))
                {
                    if (e.ParentIndexNumber is int season && e.IndexNumber is int number)
                    {
                        foreach (var n in EpisodeNumbers(number, e.IndexNumberEnd))
                        {
                            result.TryAdd(ItemKeys.Episode(tvdb, season, n), e.Id); // a double episode file holds each of them
                        }

                        result.TryAdd(ItemKeys.Season(tvdb, season), e.SeasonId);
                    }
                }
            }
        }

        return result;
    }

    /// <summary>The episode numbers one Jellyfin episode item holds: <c>IndexNumber</c> to <c>IndexNumberEnd</c>.</summary>
    /// <param name="number">First episode number.</param>
    /// <param name="end">Last episode number of a multi-episode file, if any.</param>
    /// <returns>The numbers, at least <paramref name="number"/>.</returns>
    internal static IEnumerable<int> EpisodeNumbers(int number, int? end) =>
        end is int last && last > number && last - number < 50 ? Enumerable.Range(number, last - number + 1) : [number];

    /// <summary>Whether an item is a real file outside the placeholder folder.</summary>
    /// <param name="item">Item.</param>
    /// <param name="placeholderRoot">Placeholder root.</param>
    /// <returns>True when real.</returns>
    internal static bool IsReal(BaseItem item, string? placeholderRoot)
    {
        if (item.IsVirtualItem || string.IsNullOrEmpty(item.Path))
        {
            return false;
        }

        return string.IsNullOrEmpty(placeholderRoot) || !IsUnder(item.Path, placeholderRoot);
    }

    /// <summary>Whether a path is inside a folder (segment-wise, not a string prefix).</summary>
    /// <param name="path">Path.</param>
    /// <param name="folder">Folder.</param>
    /// <returns>True when inside or equal.</returns>
    internal static bool IsUnder(string path, string folder)
    {
        var f = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var p = Path.GetFullPath(path);
        return p.Equals(f, StringComparison.Ordinal) || p.StartsWith(f + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
