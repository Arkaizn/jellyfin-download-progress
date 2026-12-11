using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Links for Jellyfin's own item menu: the film or series page in Radarr/Sonarr, and its activity page.</summary>
/// <param name="App">"Radarr" or "Sonarr".</param>
/// <param name="Page">The title's page there.</param>
/// <param name="Activity">The app's activity (queue) page.</param>
public sealed record ItemLinks(string App, string Page, string Activity);

/// <summary>
/// Finds a Jellyfin film or series in Radarr/Sonarr by its TMDB/TVDB id (one filtered lookup per menu, admins only)
/// and builds the links from the admin's settings.
/// </summary>
public sealed class ItemArrLinks
{
    private readonly IServiceApi _api;
    private readonly IConfigProvider _config;

    /// <summary>Initializes a new instance of the <see cref="ItemArrLinks"/> class.</summary>
    /// <param name="api">Service calls.</param>
    /// <param name="config">Configuration.</param>
    public ItemArrLinks(IServiceApi api, IConfigProvider config)
    {
        _api = api;
        _config = config;
    }

    /// <summary>Looks the title up.</summary>
    /// <param name="isMovie">A film (Radarr) or a series (Sonarr).</param>
    /// <param name="providerId">TMDB id for films, TVDB id for series.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The links, or null when the app is not set up or does not have the title.</returns>
    public async Task<ItemLinks?> FindAsync(bool isMovie, int providerId, CancellationToken cancellationToken)
    {
        var links = ArrLinks.From(_config.Current);
        var service = isMovie ? ServiceKind.Radarr : ServiceKind.Sonarr;
        var baseUrl = isMovie ? links.Radarr : links.Sonarr;
        if (providerId <= 0 || baseUrl.Length == 0 || !_api.IsConfigured(service))
        {
            return null;
        }

        var id = providerId.ToString(CultureInfo.InvariantCulture);
        var item = new TrackedItem { IsMovie = isMovie, TmdbId = isMovie ? providerId : null, TvdbId = isMovie ? null : providerId };
        if (isMovie)
        {
            var movies = await _api.GetAsync<List<RadarrMovie>>(service, "/api/v3/movie", [new("tmdbId", id)], cancellationToken).ConfigureAwait(false);
            var movie = movies.FirstOrDefault(m => m.TmdbId == providerId);
            item.ArrId = movie?.Id;
            item.ArrSlug = movie?.TitleSlug;
        }
        else
        {
            var series = await _api.GetAsync<List<SonarrSeries>>(service, "/api/v3/series", [new("tvdbId", id)], cancellationToken).ConfigureAwait(false);
            var show = series.FirstOrDefault(s => s.TvdbId == providerId);
            item.ArrId = show?.Id;
            item.ArrSlug = show?.TitleSlug;
        }

        var page = links.Page(item);
        return page is null ? null : new ItemLinks(isMovie ? "Radarr" : "Sonarr", page, baseUrl + "/activity/queue");
    }
}
