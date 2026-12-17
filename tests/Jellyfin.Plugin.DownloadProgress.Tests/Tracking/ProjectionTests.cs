using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ProjectionTests
{
    private static readonly Guid Alice = Guid.Parse("fc38b7bd-08fc-45a7-bd1e-66842125bce1");
    private static readonly Guid Bob = Guid.Parse("0b2a9c5e-6d7f-4e1a-9b3c-2d1e0f9a8b7c");

    private static TrackedItem Item(string key, Guid? owner) => new()
    {
        Key = key, IsMovie = true, Title = "Tears of Steel", Year = 2012, PosterPath = "/abc123.jpg",
        Step = Step.Downloading, Attention = AttentionReason.ImportBlocked, AttentionDetail = "Sample /media/movies/x.mkv",
        Requesters = owner is null ? [] : [new Requester(owner, "alice-display-name")],
        Downloads = [new DownloadRef("SAB1", ClientKind.Sabnzbd, "SABnzbd-home", [1], "Tears.of.Steel.2012.1080p-SECRETGROUP", "My Private Indexer", "usenet", "sab1")],
    };

    private static TrackingState State(params TrackedItem[] items) => new(7, items, new HashSet<string> { "Radarr" });

    [Fact]
    public void Normal_users_get_no_names_releases_indexers_clients_paths_or_service_texts()
    {
        var json = JsonSerializer.Serialize(Projection.For(State(Item("movie:1", Alice), Item("movie:2", null)), Bob, isAdmin: false));
        foreach (var hidden in new[] { "alice-display-name", "SECRETGROUP", "My Private Indexer", "SABnzbd-home", "/media/movies", "Radarr" })
        {
            Assert.DoesNotContain(hidden, json, StringComparison.Ordinal);
        }

        Assert.Contains("Tears of Steel", json, StringComparison.Ordinal);
        Assert.Contains("ImportBlocked", json, StringComparison.Ordinal); // the generic reason stays
    }

    [Fact]
    public void Every_card_whose_film_or_series_is_in_jellyfin_links_to_it()
    {
        var inLibrary = Guid.Parse("5d2f0c1e-3b4a-4c5d-8e9f-0a1b2c3d4e5f");
        var idle = Item("season:1:2", Alice);
        idle.Attention = AttentionReason.NotInArr;
        idle.Step = Step.Searching;
        idle.LibraryItemId = inLibrary;
        var busy = Item("movie:2", Alice);
        busy.LibraryItemId = inLibrary;
        var r = Projection.For(State(idle, busy), Bob, isAdmin: false);
        Assert.Equal(inLibrary, r.Items.Single(c => c.Key == "season:1:2").LibraryItemId);
        Assert.Equal(inLibrary, r.Items.Single(c => c.Key == "movie:2").LibraryItemId); // also while it downloads (0.4 link rule)
    }

    [Fact]
    public void A_grabbed_release_shows_as_downloading_to_everyone()
    {
        var item = Item("movie:1", Alice);
        item.Step = Step.Grabbed;
        Assert.Equal("Downloading", Assert.Single(Projection.For(State(item), Bob, isAdmin: true).Items).Step);
        Assert.Equal("Downloading", Assert.Single(Projection.For(State(item), Bob, isAdmin: false).Items).Step);
    }

    [Fact]
    public void Admins_get_the_details()
    {
        var r = Projection.For(State(Item("movie:1", Alice)), Bob, isAdmin: true);
        var card = Assert.Single(r.Items);
        Assert.Equal(["alice-display-name"], card.Requesters);
        Assert.Equal("Tears.of.Steel.2012.1080p-SECRETGROUP", Assert.Single(card.Downloads!).Release);
        Assert.Equal("Sample /media/movies/x.mkv", card.AttentionDetail);
        Assert.Equal(["Radarr"], r.Unavailable);
    }

    [Fact]
    public void Own_cards_come_first_and_are_marked()
    {
        var r = Projection.For(State(Item("movie:2", Bob), Item("movie:1", Alice)), Alice, isAdmin: false);
        Assert.Equal("movie:1", r.Items[0].Key);
        Assert.True(r.Items[0].Mine);
        Assert.False(r.Items[1].Mine);
    }

    [Fact]
    public void A_films_release_kind_and_cinema_date_reach_the_card()
    {
        var item = Item("movie:1", Alice);
        var day = new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.Zero);
        (item.ExpectedRelease, item.ExpectedReleaseKind, item.CinemaRelease) = (day, ReleaseKinds.Digital, day.AddDays(-60));
        var card = Projection.Card(item, Bob, false);
        Assert.Equal(day, card.ExpectedRelease);
        Assert.Equal("Digital", card.ExpectedReleaseKind);
        Assert.Equal(day.AddDays(-60), card.CinemaRelease);
    }

    [Fact]
    public void Play_link_only_when_ready()
    {
        var item = Item("movie:1", Alice);
        item.JellyfinItemId = Guid.NewGuid();
        Assert.Null(Projection.Card(item, Alice, false).ItemId);
        item.Step = Step.Ready;
        Assert.Equal(item.JellyfinItemId, Projection.Card(item, Alice, false).ItemId);
    }

    [Theory]
    [InlineData("/abc123.jpg", "https://image.tmdb.org/t/p/w342/abc123.jpg")]
    [InlineData("abc.jpg", null)]
    [InlineData("/a/b.jpg", null)]
    [InlineData("/x.jpg?y=1", null)]
    [InlineData("//evil.test/x.jpg", null)]
    [InlineData("/<script>.jpg", null)]
    [InlineData(null, null)]
    public void Poster_urls_are_only_plain_tmdb_paths(string? path, string? url) => Assert.Equal(url, Projection.PosterUrl(path));
}
