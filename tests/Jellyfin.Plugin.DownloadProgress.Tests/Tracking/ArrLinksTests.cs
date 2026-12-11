using System;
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
