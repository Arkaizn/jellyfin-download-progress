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
    public void Search_again_on_active_takes_the_searching_and_not_found_titles_that_radarr_or_sonarr_has()
        => Assert.Equal(["movie:1", "tv:3:s1", "movie:6"], Keys(AdminAction.SearchAgain, Tab.Active));

    [Fact]
    public void Search_again_on_the_requested_tab_takes_nothing()
        => Assert.Empty(Keys(AdminAction.SearchAgain, Tab.Requested));

    [Fact]
    public void Search_again_on_the_waiting_tab_takes_the_waiting_titles()
        => Assert.Equal(["tv:4:s2"], Keys(AdminAction.SearchAgain, Tab.Waiting));

    [Fact]
    public void Remove_all_requests_takes_the_not_searching_titles_with_a_seerr_request_except_not_monitored()
    {
        TrackedItem[] items =
        [
            new() { Key = "movie:1", IsMovie = true, Step = Step.Searching, Attention = AttentionReason.NotInArr, SeerrRequestIds = [1] },
            new() { Key = "tv:2:s1", Step = Step.Searching, Attention = AttentionReason.Missing, SeerrRequestIds = [2] },
            new() { Key = "tv:6:s1", Step = Step.Searching, Attention = AttentionReason.NotMonitored, SeerrRequestIds = [6] }, // no buttons, no bulk
            new() { Key = "movie:3", IsMovie = true, Step = Step.Searching, Attention = AttentionReason.NotInArr }, // no request
            new() { Key = "movie:4", IsMovie = true, Step = Step.Searching, ArrId = 4, SeerrRequestIds = [4] }, // searching
            new() { Key = "movie:5", IsMovie = true, Step = Step.PendingApproval, Attention = AttentionReason.NotInArr, SeerrRequestIds = [5] },
        ];
        Assert.Equal(["movie:1", "tv:2:s1"], AdminActions.BulkTargets(items, AdminAction.RemoveRequest, Tab.Requested).Select(i => i.Key));
        Assert.Empty(AdminActions.BulkTargets(items, AdminAction.RemoveRequest, Tab.Active));
    }

    [Fact]
    public void Removing_all_season_cards_of_a_request_together_deletes_it()
    {
        TrackedItem[] items =
        [
            new() { Key = "tv:9:s6", Step = Step.Searching, Attention = AttentionReason.NotInArr, SeerrRequestIds = [208] },
            new() { Key = "tv:9:s7", Step = Step.Searching, Attention = AttentionReason.NotInArr, SeerrRequestIds = [208] },
            new() { Key = "tv:5:s1", Step = Step.Searching, Attention = AttentionReason.NotInArr, SeerrRequestIds = [50] },
            new() { Key = "tv:5:s2", Step = Step.Downloading, ArrId = 5, SeerrRequestIds = [50] }, // still on its way
        ];
        var (delete, kept) = AdminActions.RequestsToDelete([items[0], items[1], items[2]], items);
        Assert.Equal([208], delete);
        Assert.Equal(["tv:5:s1"], kept);
    }

    [Fact]
    public void Approve_takes_pending_requests_with_a_seerr_request()
        => Assert.Equal(["movie:7"], Keys(AdminAction.Approve, Tab.Requested));

    [Theory]
    [InlineData(AdminAction.SearchAgain, Tab.Requested)]
    [InlineData(AdminAction.SearchAgain, Tab.Ready)]
    [InlineData(AdminAction.Remove, Tab.Active)]
    [InlineData(AdminAction.BlocklistAndSearch, Tab.Active)]
    [InlineData(AdminAction.Decline, Tab.Requested)]
    [InlineData(AdminAction.Approve, Tab.Waiting)]
    public void Nothing_else_runs_in_bulk(AdminAction action, Tab tab) => Assert.Empty(Keys(action, tab));
}

public class RequestsToDeleteTests
{
    private static TrackedItem Season(int n, Step step, params int[] requests) =>
        new() { Key = $"tv:9:s{n}", SeasonNumber = n, ArrId = 9, Step = step, SeerrRequestIds = [.. requests] };

    [Fact]
    public void A_request_of_its_own_is_deleted()
    {
        var s1 = Season(1, Step.Searching, 40);
        Expect([40], 0, s1, [s1, Season(2, Step.Downloading, 41)]);
    }

    [Fact]
    public void A_request_shared_with_an_unfinished_season_is_kept()
    {
        var s1 = Season(1, Step.Searching, 40);
        Expect([], 1, s1, [s1, Season(2, Step.Downloading, 40)]);
        Expect([], 1, s1, [s1, Season(2, Step.WaitingForRelease, 40)]);
    }

    [Fact]
    public void A_request_shared_only_with_a_ready_season_is_deleted()
    {
        var s1 = Season(1, Step.Searching, 40);
        Expect([40], 0, s1, [s1, Season(2, Step.Ready, 40)]);
    }

    [Fact]
    public void A_card_without_a_request_deletes_nothing()
    {
        var arrOnly = new TrackedItem { Key = "movie:5", IsMovie = true, ArrId = 5, ArrOnly = true, Step = Step.Searching };
        Expect([], 0, arrOnly, [arrOnly]);
    }

    private static void Expect(int[] delete, int kept, TrackedItem item, TrackedItem[] all)
    {
        var r = AdminActions.RequestsToDelete(item, all);
        Assert.Equal(delete, r.Delete);
        Assert.Equal(kept, r.Kept);
    }
}
