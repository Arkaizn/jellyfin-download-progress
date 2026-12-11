using Jellyfin.Plugin.DownloadProgress.Tracking;
using Jellyfin.Plugin.DownloadProgress.Webhooks;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ArrDeleteCleanupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static TrackedItem Gone(string key) => new() { Key = key, IsMovie = true, Step = Step.Searching, Attention = AttentionReason.NotInArr, SeerrRequestIds = [1] };

    [Fact]
    public void Only_titles_that_were_in_radarr_or_sonarr_just_before_the_delete_lose_their_request()
    {
        var seen = new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddMinutes(-1), ["movie:2"] = Now.AddDays(-3) };
        TrackedItem[] items = [Gone("movie:1"), Gone("movie:2"), Gone("movie:3"), new() { Key = "movie:4", IsMovie = true, ArrId = 4, SeerrRequestIds = [4] }];
        Assert.Equal(["movie:1"], ArrDeleteCleanup.Targets(items, seen, Now.AddSeconds(-30), Now).Select(i => i.Key));
    }

    [Fact]
    public void Without_a_recent_delete_webhook_nothing_is_removed()
    {
        var seen = new Dictionary<string, DateTimeOffset> { ["movie:1"] = Now.AddMinutes(-1) };
        Assert.Empty(ArrDeleteCleanup.Targets([Gone("movie:1")], seen, null, Now));
        Assert.Empty(ArrDeleteCleanup.Targets([Gone("movie:1")], seen, Now.AddMinutes(-30), Now));
    }

    [Theory]
    [InlineData("{\"eventType\":\"MovieDelete\",\"movie\":{\"id\":1}}", true)]
    [InlineData("{\"eventType\":\"SeriesDelete\"}", true)]
    [InlineData("{\"eventType\":\"MovieFileDelete\"}", false)]
    [InlineData("{\"eventType\":\"EpisodeFileDelete\"}", false)]
    [InlineData("{\"eventType\":\"Download\"}", false)]
    [InlineData("not json", false)]
    [InlineData("", false)]
    public void Only_a_film_or_series_delete_counts(string body, bool expected) => Assert.Equal(expected, WebhookEvents.IsTitleDelete(body));
}
