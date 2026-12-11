using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public class PlaceholderPlannerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static PluginConfiguration Config() => new()
    {
        PlaceholderRoot = "/data/placeholders",
        GracePeriodSeconds = 30,
        LibraryMappings =
        [
            new LibraryMapping { Source = "radarr", RootFolder = "/media/movies", JellyfinPath = "/data/movies", LibraryName = "Movies" },
            new LibraryMapping { Source = "radarr", RootFolder = "/media/movies", JellyfinPath = "/data/movies", LibraryName = "Anime Movies", QualityProfileId = 7 },
            new LibraryMapping { Source = "sonarr", RootFolder = "/media/shows/", JellyfinPath = "/data/shows", LibraryName = "Shows" },
        ],
    };

    private static TrackedItem Movie(Step step, bool arrOnly = false, int profile = 1, TimeSpan? age = null) => new()
    {
        Key = "movie:1", IsMovie = true, Title = "Tears of Steel", Year = 2012, Step = step, ArrOnly = arrOnly,
        RootFolder = "/media/movies", ArrPath = "/media/movies/Tears of Steel (2012)", QualityProfileId = profile,
        FirstSeen = Now - (age ?? TimeSpan.FromMinutes(5)),
    };

    private static PlaceholderPlan Plan(params TrackedItem[] items) =>
        PlaceholderPlanner.Plan(new ReconcileResult(items, []), Config(), _ => true, Now);

    [Theory]
    [InlineData(Step.Searching, true)]
    [InlineData(Step.Downloading, true)]
    [InlineData(Step.Importing, true)]
    [InlineData(Step.WaitingForJellyfin, true)]
    [InlineData(Step.PendingApproval, false)]
    [InlineData(Step.WaitingForRelease, false)]
    [InlineData(Step.Ready, false)]
    public void Approved_requests_get_a_placeholder_at_once(Step step, bool wanted) =>
        Assert.Equal(wanted, PlaceholderPlanner.Wanted(Movie(step), Now, TimeSpan.FromSeconds(30)));

    [Fact]
    public void Downloads_without_a_request_wait_for_the_grace_period()
    {
        var grace = TimeSpan.FromSeconds(30);
        Assert.False(PlaceholderPlanner.Wanted(Movie(Step.Downloading, arrOnly: true, age: TimeSpan.FromSeconds(10)), Now, grace));
        Assert.True(PlaceholderPlanner.Wanted(Movie(Step.Downloading, arrOnly: true, age: TimeSpan.FromSeconds(31)), Now, grace));
        Assert.False(PlaceholderPlanner.Wanted(Movie(Step.Importing, arrOnly: true, age: TimeSpan.FromSeconds(31)), Now, grace)); // finished: card only
    }

    [Fact]
    public void Titles_already_in_the_library_never_get_one()
    {
        var item = Movie(Step.Downloading);
        item.AlreadyInLibrary = true;
        Assert.False(PlaceholderPlanner.Wanted(item, Now, TimeSpan.Zero));
    }

    [Fact]
    public void Season_placeholder_goes_once_a_real_episode_is_in_jellyfin()
    {
        var season = new TrackedItem
        {
            Key = "tv:1:s1", IsMovie = false, Step = Step.Downloading,
            Episodes = [new EpisodeState(1, null, Step.Ready, 1, null), new EpisodeState(2, null, Step.Downloading, 0.5, null)],
        };
        Assert.False(PlaceholderPlanner.Wanted(season, Now, TimeSpan.Zero));
    }

    [Fact]
    public void Placeholder_goes_to_the_mapped_library_and_a_profile_rule_wins()
    {
        Assert.Equal("/data/placeholders/movies", Assert.Single(Plan(Movie(Step.Searching)).Create).LibraryFolder);
        Assert.Equal("/data/placeholders/anime-movies", Assert.Single(Plan(Movie(Step.Searching, profile: 7)).Create).LibraryFolder);
    }

    [Fact]
    public void Nothing_is_written_into_a_folder_that_is_not_a_library_path()
    {
        var plan = PlaceholderPlanner.Plan(new ReconcileResult([Movie(Step.Searching)], []), Config(), _ => false, Now);
        Assert.Empty(plan.Create);
    }

    [Fact]
    public void Ready_waiting_and_removed_items_lose_their_placeholder()
    {
        var ready = Movie(Step.Ready);
        ready.PlaceholderPath = "/data/placeholders/movies/Tears of Steel (2012)";
        var removed = new ItemMemory { Key = "movie:2", PlaceholderPath = "/data/placeholders/movies/Glass Half (2015)" };
        var plan = PlaceholderPlanner.Plan(new ReconcileResult([ready], [removed]), Config(), _ => true, Now);
        Assert.Equal(2, plan.Delete.Count);
        Assert.Empty(plan.Create);
    }

    [Fact]
    public void Imported_title_is_refreshed_at_the_path_jellyfin_sees()
    {
        var plan = Plan(Movie(Step.WaitingForJellyfin));
        Assert.Equal("/data/movies/Tears of Steel (2012)", Assert.Single(plan.RefreshReal).JellyfinPath);
    }

    [Fact]
    public void Without_a_mapping_the_library_folder_with_the_same_last_folder_names_is_used()
    {
        // Sonarr sees the NAS as /mnt/media, Jellyfin as /media: no mapping saved
        var item = new TrackedItem
        {
            Key = "tv:1:s1", IsMovie = false, Step = Step.WaitingForJellyfin, RootFolder = "/mnt/media/Movies/series",
            ArrPath = "/mnt/media/Movies/series/The Show (2020)",
        };
        string[] folders = ["/media/Movies/movies", "/media/Movies/series", "/media/Movies/Anime", "/media/Music", "/media/placeholders/series"];
        Assert.Equal("/media/Movies/series/The Show (2020)", PlaceholderPlanner.InferredPath(item, folders));
        var plan = PlaceholderPlanner.Plan(new ReconcileResult([item], []), new PluginConfiguration { PlaceholderRoot = "/media/placeholders" }, _ => true, Now, folders);
        var target = Assert.Single(plan.RefreshReal);
        Assert.Equal("/media/Movies/series/The Show (2020)", target.JellyfinPath);
        Assert.Null(target.Problem);
    }

    [Fact]
    public void Without_a_matching_library_folder_the_card_says_why()
    {
        var item = new TrackedItem
        {
            Key = "movie:1", IsMovie = true, Step = Step.WaitingForJellyfin, RootFolder = "/mnt/media/Movies/Anime-Movies",
            ArrPath = "/mnt/media/Movies/Anime-Movies/Film (2020)",
        };
        var plan = PlaceholderPlanner.Plan(new ReconcileResult([item], []), new PluginConfiguration(), _ => true, Now, ["/media/Movies/movies"]);
        var target = Assert.Single(plan.RefreshReal);
        Assert.Null(target.JellyfinPath);
        Assert.Contains("/mnt/media/Movies/Anime-Movies", target.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_tie_between_two_library_folders_gives_no_guess()
    {
        var item = new TrackedItem { Key = "movie:1", IsMovie = true, RootFolder = "/mnt/a/films", ArrPath = "/mnt/a/films/Film" };
        Assert.Null(PlaceholderPlanner.InferredPath(item, ["/x/films", "/y/films"]));
        Assert.Null(PlaceholderPlanner.InferredPath(new TrackedItem { Key = "m", RootFolder = "/mnt/films", ArrPath = "/mnt/films/../etc" }, ["/media/films"]));
    }

    [Theory]
    [InlineData("/media/movies/../etc")]
    [InlineData("/media/moviesX/Film")]
    [InlineData("/elsewhere/Film")]
    public void Path_translation_refuses_anything_outside_the_root(string arrPath)
    {
        var item = Movie(Step.WaitingForJellyfin);
        item.ArrPath = arrPath;
        Assert.Null(PlaceholderPlanner.JellyfinPath(Config(), item));
    }

    [Fact]
    public void Season_with_imported_episodes_is_refreshed_even_while_others_still_search()
    {
        var season = new TrackedItem
        {
            Key = "tv:1:s1", IsMovie = false, Step = Step.Searching, RootFolder = "/media/shows", ArrPath = "/media/shows/Pioneer One (2010)",
            Episodes = [new EpisodeState(1, null, Step.Searching, 0, null), new EpisodeState(3, null, Step.WaitingForJellyfin, 1, null)],
        };
        Assert.Equal("/data/shows/Pioneer One (2010)", Assert.Single(Plan(season).RefreshReal).JellyfinPath);
        Assert.True(Cadence.AwaitingJellyfin([season]));
    }
}
