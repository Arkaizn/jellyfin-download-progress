using Jellyfin.Plugin.DownloadProgress.Tracking;
using Jellyfin.Plugin.DownloadProgress.Webhooks;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ArrDeleteCleanupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    // just deleted: no Radarr id any more, not yet marked "Not searching" (that takes 10 minutes for new titles)
    private static TrackedItem Gone(string key, int tmdb) => new() { Key = key, IsMovie = true, TmdbId = tmdb, Step = Step.Searching, SeerrRequestIds = [tmdb] };

    [Fact]
    public void Only_the_title_the_delete_names_loses_its_request_and_only_once_radarr_no_longer_has_it()
    {
        var seen = new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddMinutes(-1), ["movie:2"] = Now.AddMinutes(-1), ["movie:3"] = Now.AddDays(-3) };
        var deletes = new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddSeconds(-30), ["movie:3"] = Now.AddSeconds(-30), ["movie:4"] = Now.AddSeconds(-30) };
        TrackedItem[] items =
        [
            Gone("movie:1", 1),
            Gone("movie:2", 2), // also gone from Radarr just now, but not the deleted title
            Gone("movie:3", 3), // not in Radarr for days
            new() { Key = "movie:4", IsMovie = true, TmdbId = 4, ArrId = 4, SeerrRequestIds = [4] }, // still in Radarr: the webhook proves nothing
        ];
        Assert.Equal(["movie:1"], ArrDeleteCleanup.Targets(items, seen, deletes, true, Now).Select(i => i.Key));
    }

    [Fact]
    public void A_deleted_series_takes_all_its_season_cards()
    {
        var seen = new Dictionary<string, DateTimeOffset> { ["tv:9:s1"] = Now.AddMinutes(-1), ["tv:9:s2"] = Now.AddMinutes(-1) };
        var deletes = new Dictionary<string, DateTimeOffset> { ["tv:9"] = Now.AddSeconds(-10) };
        TrackedItem[] items =
        [
            new() { Key = "tv:9:s1", TvdbId = 9, SeasonNumber = 1, Step = Step.Searching, SeerrRequestIds = [5] },
            new() { Key = "tv:9:s2", TvdbId = 9, SeasonNumber = 2, Step = Step.Searching, SeerrRequestIds = [5] },
        ];
        Assert.Equal(2, ArrDeleteCleanup.Targets(items, seen, deletes, true, Now).Count);
    }

    [Fact]
    public void Nothing_goes_without_a_recent_delete_or_after_an_incomplete_read()
    {
        var seen = new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddMinutes(-1) };
        TrackedItem[] items = [Gone("movie:1", 1)];
        Assert.Empty(ArrDeleteCleanup.Targets(items, seen, new Dictionary<string, DateTimeOffset>(), true, Now));
        Assert.Empty(ArrDeleteCleanup.Targets(items, seen, new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddMinutes(-30) }, true, Now));
        Assert.Empty(ArrDeleteCleanup.Targets(items, seen, new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddSeconds(-30) }, false, Now));
    }

    [Theory]
    [InlineData("{\"eventType\":\"MovieDelete\",\"movie\":{\"id\":1,\"tmdbId\":406956}}", "movie:406956")]
    [InlineData("{\"eventType\":\"SeriesDelete\",\"series\":{\"id\":3,\"tvdbId\":170551}}", "tv:170551")]
    [InlineData("{\"eventType\":\"MovieDelete\"}", null)]
    [InlineData("{\"eventType\":\"MovieFileDelete\",\"movie\":{\"tmdbId\":5}}", null)]
    [InlineData("{\"eventType\":\"Download\"}", null)]
    [InlineData("not json", null)]
    [InlineData("", null)]
    public void Only_a_film_or_series_delete_names_a_title(string body, string? expected) => Assert.Equal(expected, WebhookEvents.DeletedTitle(body));
}
