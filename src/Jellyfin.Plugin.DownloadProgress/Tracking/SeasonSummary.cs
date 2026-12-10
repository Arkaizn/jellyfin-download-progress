namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>A count of episodes in one state.</summary>
/// <param name="State">State name (done, downloading, waiting...).</param>
/// <param name="Count">Episodes.</param>
public sealed record StateCount(string State, int Count);

/// <summary>"6 of 10 episodes done" plus at most two states, the most common first. Never "missing".</summary>
/// <param name="Done">Episodes playable.</param>
/// <param name="Total">Episodes on the card (requested and further).</param>
/// <param name="States">At most two states.</param>
public sealed record SeasonSummaryDto(int Done, int Total, IReadOnlyList<StateCount> States);

/// <summary>Builds <see cref="SeasonSummaryDto"/>.</summary>
public static class SeasonSummary
{
    /// <summary>Summarizes a season card.</summary>
    /// <param name="episodes">Episodes.</param>
    /// <returns>The summary, or null for films.</returns>
    public static SeasonSummaryDto? From(IReadOnlyList<EpisodeState> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        if (episodes.Count == 0)
        {
            return null;
        }

        var states = episodes
            .GroupBy(e => StateName(e.Step))
            .Select(g => new StateCount(g.Key, g.Count()))
            .OrderByDescending(s => s.Count)
            .ThenBy(s => Rank(s.State))
            .Take(2)
            .ToList();
        return new SeasonSummaryDto(episodes.Count(e => e.Step == Step.Ready), episodes.Count, states);
    }

    /// <summary>The user-facing state name of a step.</summary>
    /// <param name="step">Step.</param>
    /// <returns>Name.</returns>
    public static string StateName(Step step) => step switch
    {
        Step.Ready => "done",
        Step.WaitingForJellyfin or Step.Importing => "importing",
        Step.Unpacking => "unpacking",
        Step.Verifying or Step.Repairing => "verifying",
        Step.Downloading or Step.Grabbed => "downloading",
        Step.Paused => "paused",
        Step.WaitingForRelease => "waiting",
        Step.PendingApproval => "requested",
        _ => "searching",
    };

    // On equal counts, the state further along comes first.
    private static int Rank(string state) => state switch
    {
        "done" => 0,
        "importing" => 1,
        "unpacking" => 2,
        "verifying" => 3,
        "downloading" => 4,
        "paused" => 5,
        "searching" => 6,
        "requested" => 7,
        _ => 8,
    };
}
