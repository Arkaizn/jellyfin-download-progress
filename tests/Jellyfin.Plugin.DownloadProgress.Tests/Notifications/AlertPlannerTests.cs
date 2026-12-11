using Jellyfin.Plugin.DownloadProgress.Notifications;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Notifications;

public class AlertPlannerTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Alice = Guid.Parse("fc38b7bd-08fc-45a7-bd1e-66842125bce1");
    private readonly Dictionary<string, ItemMemory> _memory = new(StringComparer.Ordinal);

    private TrackedItem Film(Step step, AttentionReason attention = AttentionReason.None, Guid? itemId = null, bool newMemory = true)
    {
        const string key = "movie:133701";
        if (!_memory.ContainsKey(key))
        {
            _memory[key] = new ItemMemory { Key = key, AlertsInitialized = newMemory };
        }

        return new TrackedItem
        {
            Key = key, IsMovie = true, Title = "Tears of Steel", Year = 2012, PosterPath = "/p.jpg", Step = step, Attention = attention,
            JellyfinItemId = itemId, Requesters = [new Requester(Alice, "alice")],
        };
    }

    private TrackedItem Season(params Step[] episodes)
    {
        const string key = "tv:33050:s1";
        _memory.TryAdd(key, new ItemMemory { Key = key, AlertsInitialized = true });
        return new TrackedItem
        {
            Key = key, Title = "Pioneer One", SeasonNumber = 1, TvdbId = 33050, Step = Step.Downloading,
            Episodes = episodes.Select((s, i) => new EpisodeState(i + 1, null, s, 0, null)).ToList(),
        };
    }

    private IReadOnlyList<Alert> Plan(TrackedItem item, DateTimeOffset? now = null) => AlertPlanner.Plan([item], _memory, now ?? T0);

    [Fact]
    public void Ready_alerts_once_and_only_with_the_real_item()
    {
        Assert.Empty(Plan(Film(Step.WaitingForJellyfin)));
        Assert.Empty(Plan(Film(Step.Ready))); // no Jellyfin item yet: not playable
        var alert = Assert.Single(Plan(Film(Step.Ready, itemId: Guid.NewGuid())));
        Assert.Equal(AlertKind.Ready, alert.Kind);
        Assert.Equal("https://image.tmdb.org/t/p/w342/p.jpg", alert.PosterUrl);
        Assert.Empty(Plan(Film(Step.Ready, itemId: Guid.NewGuid())));
    }

    [Fact]
    public void Pending_request_alerts_admins_once()
    {
        var a = Assert.Single(Plan(Film(Step.PendingApproval)));
        Assert.Equal(AlertKind.PendingApproval, a.Kind);
        Assert.True(a.AdminOnly);
        Assert.Empty(Plan(Film(Step.PendingApproval)));
        Assert.Empty(Plan(Film(Step.Searching)));
    }

    [Fact]
    public void Attention_alerts_once_per_trouble_and_flapping_does_not_repeat_it()
    {
        Assert.Single(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed)));
        Assert.Empty(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed), T0.AddMinutes(1)));
        Assert.Empty(Plan(Film(Step.Downloading), T0.AddMinutes(2)));
        Assert.Empty(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed), T0.AddMinutes(3))); // back within 10 min
        var other = Assert.Single(Plan(Film(Step.Importing, AttentionReason.ImportBlocked), T0.AddMinutes(4)));
        Assert.Equal("needs attention: import failed", other.State);
    }

    [Fact]
    public void The_same_trouble_alerts_again_after_a_quiet_spell()
    {
        Assert.Single(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed)));
        Assert.Empty(Plan(Film(Step.Downloading), T0.AddMinutes(1)));
        Assert.Empty(Plan(Film(Step.Downloading), T0.AddMinutes(12)));
        Assert.Single(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed), T0.AddMinutes(13)));
    }

    [Fact]
    public void State_from_before_alerts_existed_is_not_news()
    {
        Assert.Empty(Plan(Film(Step.Ready, AttentionReason.None, Guid.NewGuid(), newMemory: false)));
        Assert.True(_memory["movie:133701"].AlertsInitialized);
        Assert.Empty(Plan(Film(Step.Ready, AttentionReason.None, Guid.NewGuid())));
    }

    [Fact]
    public void Old_pending_and_troubled_items_are_baselined_too()
    {
        Assert.Empty(Plan(Film(Step.PendingApproval, AttentionReason.None, null, newMemory: false)));
        Assert.Empty(Plan(Film(Step.PendingApproval)));
        _memory.Clear();
        Assert.Empty(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed, null, newMemory: false)));
        Assert.Empty(Plan(Film(Step.Downloading, AttentionReason.DownloadFailed)));
    }

    [Fact]
    public void Season_alerts_for_newly_ready_episodes_only()
    {
        var a = Assert.Single(Plan(Season(Step.Ready, Step.Ready, Step.Downloading)));
        Assert.Equal(AlertKind.EpisodesReady, a.Kind);
        Assert.Equal([1, 2], a.Episodes);
        Assert.Equal("2 new episodes ready to watch", a.State);
        Assert.Equal("Pioneer One, season 1", a.Name);
        Assert.Empty(Plan(Season(Step.Ready, Step.Ready, Step.Downloading)));
        Assert.Equal("episode 3 ready to watch", Assert.Single(Plan(Season(Step.Ready, Step.Ready, Step.Ready))).State);
    }

    [Fact]
    public void An_outage_alerts_once_per_service_not_per_card()
    {
        var items = Enumerable.Range(1, 3).Select(n =>
        {
            var key = $"movie:{n}";
            _memory[key] = new ItemMemory { Key = key, AlertsInitialized = true };
            return new TrackedItem { Key = key, IsMovie = true, Title = $"Film {n}", Step = Step.Downloading, Attention = AttentionReason.ClientUnavailable, AttentionDetail = "SABnzbd" };
        }).ToList();
        var a = Assert.Single(AlertPlanner.Plan(items, _memory, T0));
        Assert.Equal("SABnzbd", a.Name);
        Assert.Equal("needs attention: download client unreachable", a.State);
        Assert.Empty(AlertPlanner.Plan(items, _memory, T0.AddMinutes(1)));
    }

    [Fact]
    public void Items_without_memory_are_skipped()
    {
        var item = Film(Step.PendingApproval);
        _memory.Clear();
        Assert.Empty(Plan(item));
    }
}
