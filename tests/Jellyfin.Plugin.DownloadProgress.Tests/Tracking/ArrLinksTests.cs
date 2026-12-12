using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ArrLinksTests
{
    private static readonly ArrLinks Links = ArrLinks.From(new PluginConfiguration
    {
        RadarrUrl = "http://radarr:7878", RadarrLinkUrl = "https://radarr.example.org/",
        SonarrUrl = "http://sonarr:8989",
    });

    private static TrackedItem Movie(int? arrId = 7) => new() { Key = "movie:603", IsMovie = true, TmdbId = 603, ArrId = arrId, ArrSlug = "603" };

    private static TrackedItem Season(string? slug = "pioneer-one") => new() { Key = "tv:170551:s1", TvdbId = 170551, SeasonNumber = 1, ArrId = 12, ArrSlug = slug };

    [Fact]
    public void Link_address_wins_over_the_connection_url_and_falls_back_to_it()
    {
        Assert.Equal("https://radarr.example.org/movie/603", Links.Page(Movie()));
        Assert.Equal("http://sonarr:8989/series/pioneer-one", Links.Page(Season()));
    }

    [Fact]
    public void Client_link_uses_its_link_address_or_the_connection_url_while_a_download_exists()
    {
        var links = ArrLinks.From(new PluginConfiguration
        {
            SabnzbdUrl = "http://sabnzbd:8080", SabnzbdLinkUrl = "https://sab.example.org",
            QbittorrentUrl = "http://qbittorrent:8080/",
        });
        var m = Movie();
        Assert.Null(links.Client(m));
        m.Downloads.Add(new DownloadRef("abc", ClientKind.Sabnzbd, "SABnzbd", [], null, null, null, "abc"));
        Assert.Equal(("SABnzbd", "https://sab.example.org/"), links.Client(m));
        m.Downloads[0] = m.Downloads[0] with { Client = ClientKind.QBittorrent };
        Assert.Equal(("qBittorrent", "http://qbittorrent:8080/"), links.Client(m));
        m.Downloads[0] = m.Downloads[0] with { Client = null }; // a client the plugin does not know
        Assert.Null(links.Client(m));
        Assert.Null(Projection.Card(m, Guid.Empty, isAdmin: false, links).ClientUrl); // admins only
    }

    [Fact]
    public void Queue_link_only_while_a_download_runs()
    {
        var m = Movie();
        Assert.Null(Links.Queue(m));
        m.Downloads.Add(new DownloadRef("abc", null, null, [], null, null, null, "abc"));
        Assert.Equal("https://radarr.example.org/activity/queue", Links.Queue(m));
    }

    [Fact]
    public void No_link_when_the_app_does_not_have_the_title_or_the_slug_is_odd()
    {
        Assert.Null(Links.Page(Movie(arrId: null)));
        Assert.Null(Links.Page(Season(slug: null)));
        Assert.Null(Links.Page(Season(slug: "../../admin?x=1")));
        Assert.Null(ArrLinks.None.Page(Movie()));
    }

    [Fact]
    public void Only_admins_get_links()
    {
        var m = Movie();
        Assert.NotNull(Projection.Card(m, Guid.Empty, isAdmin: true, Links).ArrUrl);
        Assert.Null(Projection.Card(m, Guid.Empty, isAdmin: false, Links).ArrUrl);
        Assert.Null(Projection.Card(m, Guid.Empty, isAdmin: false, Links).ArrQueueUrl);
    }
}

public class ItemArrLinksTests
{
    private sealed class Api : IServiceApi
    {
        public List<string> Calls { get; } = [];

        public bool IsConfigured(ServiceKind service) => true;

        public Task<T> GetAsync<T>(ServiceKind service, string path, IEnumerable<KeyValuePair<string, string>>? query, CancellationToken cancellationToken)
        {
            var q = string.Join("&", (query ?? []).Select(p => p.Key + "=" + p.Value));
            Calls.Add($"{service} {path}?{q}");
            object result = path == "/api/v3/movie"
                ? new List<RadarrMovie> { new() { Id = 7, TmdbId = 603, TitleSlug = "603" } }.Where(m => q == "tmdbId=603").ToList()
                : new List<SonarrSeries> { new() { Id = 12, TvdbId = 170551, TitleSlug = "pioneer-one" } }.Where(s => q == "tvdbId=170551").ToList();
            return Task.FromResult((T)result);
        }
    }

    private sealed class Config(PluginConfiguration c) : IConfigProvider
    {
        public PluginConfiguration Current => c;

        public void Save(PluginConfiguration configuration)
        {
        }
    }

    private static ItemArrLinks Links(Api api, string radarr = "http://radarr:7878") =>
        new(api, new Config(new PluginConfiguration { RadarrUrl = radarr, SonarrUrl = "http://sonarr:8989", SonarrLinkUrl = "https://sonarr.example.org" }));

    [Fact]
    public async Task Film_and_series_are_found_by_their_ids_with_one_filtered_call_each()
    {
        var api = new Api();
        Assert.Equal(new ItemLinks("Radarr", "http://radarr:7878/movie/603", "http://radarr:7878/activity/queue"), await Links(api).FindAsync(true, 603, default));
        Assert.Equal(new ItemLinks("Sonarr", "https://sonarr.example.org/series/pioneer-one", "https://sonarr.example.org/activity/queue"), await Links(api).FindAsync(false, 170551, default));
        Assert.Equal(["Radarr /api/v3/movie?tmdbId=603", "Sonarr /api/v3/series?tvdbId=170551"], api.Calls);
    }

    [Fact]
    public async Task Nothing_for_titles_the_app_does_not_have_or_without_an_address()
    {
        var api = new Api();
        Assert.Null(await Links(api).FindAsync(true, 999, default));
        Assert.Null(await Links(api, radarr: string.Empty).FindAsync(true, 603, default));
        Assert.Null(await Links(api).FindAsync(true, 0, default));
        Assert.Single(api.Calls);
    }
}
