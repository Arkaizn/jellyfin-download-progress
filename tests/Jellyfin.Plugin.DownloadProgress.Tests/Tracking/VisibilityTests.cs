using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Notifications;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class VisibilityTests
{
    private static readonly Guid Alice = Guid.Parse("fc38b7bd08fc45a7bd1e66842125bce1");
    private static readonly Guid Admin = Guid.Parse("0b2a9c5e6d7f4e1a9b3c2d1e0f9a8b7c");
    private static readonly Guid InMovies = Guid.NewGuid();
    private static readonly Guid InAnime = Guid.NewGuid();

    private static readonly PluginConfiguration Config = new()
    {
        LibraryMappings =
        [
            new LibraryMapping { Source = "radarr", RootFolder = "/media/movies", LibraryName = "Movies", JellyfinPath = "/data/movies" },
            new LibraryMapping { Source = "radarr", RootFolder = "/media/anime-movies", LibraryName = "Anime Movies", JellyfinPath = "/data/anime-movies" },
        ],
    };

    // A user who may open "Movies" but not "Anime Movies"; Jellyfin knows two items, one in each.
    private static readonly UserAccess MoviesOnly = new(false, new HashSet<string>(["movies"], StringComparer.OrdinalIgnoreCase),
        id => id == InMovies ? true : id == InAnime ? false : null);

    private static TrackedItem Film(string root, Guid? jellyfin = null, params Guid[] bars) => new()
    {
        Key = "movie:" + root.Length, IsMovie = true, RootFolder = root, Step = Step.Downloading, JellyfinItemId = jellyfin, BarItemIds = [.. bars],
        Requesters = [new Requester(Alice, "alice")],
    };

    [Fact]
    public void Titles_not_in_jellyfin_yet_follow_the_library_they_will_go_to()
    {
        Assert.True(Visibility.CanSee(Film("/media/movies"), MoviesOnly, Config));
        Assert.False(Visibility.CanSee(Film("/media/anime-movies"), MoviesOnly, Config));
        Assert.False(Visibility.CanSee(Film("/media/unmapped"), MoviesOnly, Config)); // unknown library: hidden
    }

    [Fact]
    public void Jellyfin_decides_for_titles_it_already_has()
    {
        // mapped to Movies, but the placeholder or old copy lies in Anime Movies: Jellyfin says no
        Assert.False(Visibility.CanSee(Film("/media/movies", null, InAnime), MoviesOnly, Config));
        Assert.True(Visibility.CanSee(Film("/media/anime-movies", InMovies), MoviesOnly, Config));
        Assert.True(Visibility.CanSee(Film("/media/anime-movies", null, Guid.NewGuid()), new UserAccess(true, new HashSet<string>(), _ => null), Config));
    }

    [Fact]
    public void Users_with_every_library_see_everything_jellyfin_allows()
    {
        var all = new UserAccess(true, new HashSet<string>(), id => id != InAnime);
        Assert.True(Visibility.CanSee(Film("/media/unmapped"), all, Config));
        Assert.False(Visibility.CanSee(Film("/media/movies", null, InAnime), all, Config)); // e.g. a parental rating
        Assert.False(Visibility.CanSee(Film("/media/movies"), UserAccess.Nothing, Config));
    }

    [Fact]
    public void The_response_for_a_normal_user_leaves_hidden_titles_out_and_admins_see_all()
    {
        var state = new TrackingState(1, [Film("/media/movies"), Film("/media/anime-movies")], new HashSet<string>());
        bool CanSee(TrackedItem i) => Visibility.CanSee(i, MoviesOnly, Config);
        var user = Projection.For(state, Alice, isAdmin: false, canSee: CanSee);
        Assert.Equal(["movie:13"], user.Items.Select(c => c.Key));
        Assert.Equal(2, Projection.For(state, Admin, isAdmin: true, canSee: CanSee).Items.Count);
    }

    [Fact]
    public void Alerts_skip_normal_users_who_may_not_see_the_title_but_never_admins()
    {
        var to = Receivers.OnlyVisible(new HashSet<Guid> { Alice, Admin }, [Admin], _ => false);
        Assert.Equal([Admin], to);
        Assert.Equal(2, Receivers.OnlyVisible(new HashSet<Guid> { Alice, Admin }, [Admin], _ => true).Count);
    }
}
