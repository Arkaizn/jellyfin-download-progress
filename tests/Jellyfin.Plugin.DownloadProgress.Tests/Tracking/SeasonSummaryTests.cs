using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class SeasonSummaryTests
{
    private static List<EpisodeState> Eps(params Step[] steps) =>
        steps.Select((s, i) => new EpisodeState(i + 1, null, s, 0, null)).ToList();

    [Fact]
    public void Counts_done_and_shows_the_two_biggest_states_majority_first()
    {
        var s = SeasonSummary.From(Eps(Step.Ready, Step.Ready, Step.Ready, Step.Ready, Step.Ready, Step.Ready,
            Step.Downloading, Step.Searching, Step.Searching, Step.WaitingForRelease))!;
        Assert.Equal(6, s.Done);
        Assert.Equal(10, s.Total);
        Assert.Equal(2, s.States.Count);
        Assert.Equal(new StateCount("done", 6), s.States[0]);
        Assert.Equal(new StateCount("searching", 2), s.States[1]);
    }

    [Fact]
    public void Ties_put_the_state_further_along_first_and_nothing_is_missing()
    {
        var s = SeasonSummary.From(Eps(Step.Downloading, Step.Unpacking))!;
        Assert.Equal("unpacking", s.States[0].State);
        Assert.DoesNotContain(s.States, x => x.State == "missing");
    }

    [Fact]
    public void Films_have_no_summary() => Assert.Null(SeasonSummary.From([]));
}
