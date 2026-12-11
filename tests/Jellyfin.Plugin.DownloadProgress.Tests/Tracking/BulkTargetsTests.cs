using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class BulkTargetsTests
{
    private static readonly TrackedItem[] Items =
    [
        new() { Key = "movie:1", IsMovie = true, Step = Step.Searching, ArrId = 1 },
        new() { Key = "movie:2", IsMovie = true, Step = Step.Searching }, // not in Radarr yet
        new() { Key = "tv:3:s1", Step = Step.Searching, ArrId = 3, SeasonNumber = 1 },
        new() { Key = "tv:4:s2", Step = Step.WaitingForRelease, ArrId = 4, SeasonNumber = 2 },
        new() { Key = "movie:5", IsMovie = true, Step = Step.Downloading, ArrId = 5 },
        new() { Key = "movie:6", IsMovie = true, Step = Step.Searching, ArrId = 6, Attention = AttentionReason.NoReleaseFound }, // on Not found
        new() { Key = "movie:7", IsMovie = true, Step = Step.PendingApproval, SeerrRequestIds = [70] },
        new() { Key = "movie:8", IsMovie = true, Step = Step.PendingApproval },
    ];

    private static string[] Keys(AdminAction action, Tab tab) => AdminActions.BulkTargets(Items, action, tab).Select(i => i.Key).ToArray();

    [Fact]
    public void Search_again_takes_the_searching_titles_of_the_requested_tab_that_radarr_or_sonarr_has()
        => Assert.Equal(["movie:1", "tv:3:s1"], Keys(AdminAction.SearchAgain, Tab.Requested));

    [Fact]
    public void Search_again_on_the_not_found_tab_takes_the_not_found_titles()
        => Assert.Equal(["movie:6"], Keys(AdminAction.SearchAgain, Tab.NotFound));

    [Fact]
    public void Search_again_on_the_waiting_tab_takes_the_waiting_titles()
        => Assert.Equal(["tv:4:s2"], Keys(AdminAction.SearchAgain, Tab.Waiting));

    [Fact]
    public void Approve_takes_pending_requests_with_a_seerr_request()
        => Assert.Equal(["movie:7"], Keys(AdminAction.Approve, Tab.Requested));

    [Theory]
    [InlineData(AdminAction.SearchAgain, Tab.Active)]
    [InlineData(AdminAction.SearchAgain, Tab.Ready)]
    [InlineData(AdminAction.Remove, Tab.Active)]
    [InlineData(AdminAction.BlocklistAndSearch, Tab.Active)]
    [InlineData(AdminAction.Decline, Tab.Requested)]
    [InlineData(AdminAction.Approve, Tab.Waiting)]
    public void Nothing_else_runs_in_bulk(AdminAction action, Tab tab) => Assert.Empty(Keys(action, tab));
}
