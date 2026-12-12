using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ReconcilerSeasonTests
{
    private const int Tvdb = 170551;
    private const int SeriesId = 1;
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Key = ItemKeys.Season(Tvdb, 1);

    private readonly Dictionary<string, ItemMemory> _memory = new(StringComparer.Ordinal);

    private static SeerrRequest Request(SeerrRequestStatus status = SeerrRequestStatus.Approved) => new()
    {
        Id = 3, Status = status, Type = "tv",
        Media = new SeerrMedia { TmdbId = 33050, TvdbId = Tvdb, Status = SeerrMediaStatus.Processing },
        RequestedBy = new SeerrUser { Id = 2, JellyfinUserId = "fc38b7bd08fc45a7bd1e66842125bce1" },
        Seasons = [new SeerrSeason { SeasonNumber = 1, Status = status }],
    };

    private static List<SonarrEpisode> Episodes(int count, Func<int, bool>? hasFile = null, Func<int, DateTimeOffset?>? aired = null) =>
        Enumerable.Range(1, count).Select(n => new SonarrEpisode
        {
            Id = 100 + n, SeriesId = SeriesId, SeasonNumber = 1, EpisodeNumber = n, Title = $"Episode {n}",
            HasFile = hasFile?.Invoke(n) ?? false, AirDateUtc = aired is null ? T0.AddYears(-10) : aired(n), Monitored = true, LastSearchTime = T0.AddYears(-1),
        }).ToList();

    private static ArrQueueRecord Rec(int episode, string downloadId, double size = 100, double left = 50) => new()
    {
        Id = 1000 + episode, SeriesId = SeriesId, EpisodeId = 100 + episode, SeasonNumber = 1, DownloadId = downloadId,
        TrackedDownloadState = "downloading", Status = "downloading", Size = size, Sizeleft = left, Protocol = "usenet",
    };

    private static ServiceSnapshot Snap(DateTimeOffset now, List<SonarrEpisode> eps, IEnumerable<SeerrRequest>? requests = null,
        IEnumerable<ArrQueueRecord>? queue = null, IEnumerable<ClientDownload>? jobs = null, IEnumerable<int>? inJellyfin = null, bool seriesInJellyfin = false)
    {
        var jf = (inJellyfin ?? []).ToDictionary(n => ItemKeys.Episode(Tvdb, 1, n), _ => Guid.NewGuid());
        if (seriesInJellyfin)
        {
            jf[ItemKeys.Series(Tvdb)] = Guid.NewGuid();
        }

        return new ServiceSnapshot
        {
            Now = now,
            Requests = (requests ?? [Request()]).ToList(),
            Series = new Dictionary<int, SonarrSeries> { [SeriesId] = new() { Id = SeriesId, TvdbId = Tvdb, Title = "Pioneer One", Year = 2010, RootFolderPath = "/media/shows" } },
            Episodes = new Dictionary<int, IReadOnlyList<SonarrEpisode>> { [SeriesId] = eps },
            SonarrQueue = (queue ?? []).ToList(),
            Jobs = (jobs ?? []).ToDictionary(j => j.DownloadId),
            InJellyfin = jf,
        };
    }

    private TrackedItem One(ServiceSnapshot s) => Assert.Single(Reconciler.Build(s, _memory, new ReconcileOptions()).Items);

    [Fact]
    public void Season_sonarr_does_not_have_or_does_not_monitor_says_nothing_searches()
    {
        var s = Snap(T0, Episodes(3));
        s.ArrRead.Add(ServiceNames.Sonarr);
        One(s);

        // monitored season: a normal search
        s = Snap(T0.AddHours(1), Episodes(3));
        s.ArrRead.Add(ServiceNames.Sonarr);
        s.Series[SeriesId].Seasons = [new SonarrSeason { SeasonNumber = 1, Monitored = true }];
        Assert.Equal(AttentionReason.None, One(s).Attention);

        s.Series[SeriesId].Seasons = [new SonarrSeason { SeasonNumber = 1, Monitored = false }];
        var item = One(s);
        Assert.Equal(AttentionReason.NotMonitored, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);

        // Seerr asked for a season Sonarr numbers differently (TMDB vs TVDB): no card for a season Sonarr does not have
        s = Snap(T0.AddHours(1), []);
        s.ArrRead.Add(ServiceNames.Sonarr);
        s.Series[SeriesId].Seasons = [new SonarrSeason { SeasonNumber = 0 }, new SonarrSeason { SeasonNumber = 2 }];
        Assert.Empty(Reconciler.Build(s, _memory, new ReconcileOptions()).Items);

        // while Sonarr cannot be read, the card stays as it was rather than vanish
        s = Snap(T0.AddHours(1), []);
        s.Series[SeriesId].Seasons = [new SonarrSeason { SeasonNumber = 0 }, new SonarrSeason { SeasonNumber = 2 }];
        Assert.Single(Reconciler.Build(s, _memory, new ReconcileOptions()).Items);

        // the show is gone from Sonarr (the card was seen again an hour ago: past the 10 minutes)
        s = Snap(T0.AddHours(2), []);
        s.ArrRead.Add(ServiceNames.Sonarr);
        s.Series = new Dictionary<int, SonarrSeries>();
        item = One(s);
        Assert.Equal(AttentionReason.NotInArr, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);
    }

    [Fact]
    public void Season_not_found_clock_uses_sonarr_added_date_and_first_aired_missing_episode()
    {
        // added 50 days ago, aired years ago: not found
        var s = Snap(T0, Episodes(3));
        s.Series[SeriesId].Added = T0.AddDays(-50);
        var item = One(s);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.True(item.NotFound);
        Assert.Equal(AttentionReason.NoReleaseFound, item.Attention);
        Assert.Equal(T0.AddDays(-50), item.SearchingSince);

        // the missing episodes aired only 5 days ago: a normal search since then
        _memory.Clear();
        s = Snap(T0, Episodes(3, aired: n => T0.AddDays(-6 + n)));
        s.Series[SeriesId].Added = T0.AddDays(-50);
        item = One(s);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.Equal(T0.AddDays(-5), item.SearchingSince);
    }

    [Fact]
    public void Season_with_request_removed_and_monitoring_off_goes_even_with_some_files()
    {
        var eps = Episodes(4, hasFile: n => n == 1);
        One(Snap(T0, eps, inJellyfin: [1]));
        var s = Snap(T0.AddHours(1), eps, requests: [], inJellyfin: [1]);
        s.Series[SeriesId].Seasons = [new SonarrSeason { SeasonNumber = 1, Monitored = false }];
        Assert.Empty(Reconciler.Build(s, _memory, new ReconcileOptions()).Items);
    }

    [Fact]
    public void Mixed_season_lists_every_requested_episode_and_is_active()
    {
        var eps = Episodes(6, hasFile: n => n <= 3);
        var item = One(Snap(T0, eps, queue: [Rec(4, "SAB4")], jobs: [new ClientDownload("SAB4", ClientKind.Sabnzbd, ClientPhase.Downloading, 0.4, 100, 60, null, null)], inJellyfin: [1, 2, 3]));
        Assert.Equal(Key, item.Key);
        Assert.Equal("Pioneer One", item.Title);
        Assert.Equal(1, item.SeasonNumber);
        Assert.Equal(Step.Downloading, item.Step);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.Equal(6, item.Episodes.Count);
        Assert.Equal(3, item.Episodes.Count(e => e.Step == Step.Ready));
        Assert.Equal(Step.Downloading, item.Episodes[3].Step);
        Assert.Equal(2, item.Episodes.Count(e => e.Step == Step.Searching));
        Assert.True(item.AlreadyInLibrary); // episodes of this show exist already: no placeholder
    }

    [Fact]
    public void Season_pack_counts_its_bytes_once()
    {
        var eps = Episodes(6);
        var pack = Enumerable.Range(1, 6).Select(n => Rec(n, "PACK", size: 600, left: 300)).ToList();
        var item = One(Snap(T0, eps, queue: pack));
        Assert.Equal(600, item.TotalBytes);
        Assert.Equal(300, item.LeftBytes);
        Assert.Equal(0.5, item.Progress, 3);
        var dl = Assert.Single(item.Downloads);
        Assert.Equal(6, dl.QueueIds.Count);
        Assert.All(item.Episodes, e => Assert.Equal(Step.Downloading, e.Step));
        Assert.False(item.AlreadyInLibrary);
    }

    [Fact]
    public void Partly_aired_season_waits_once_the_aired_episodes_are_done()
    {
        var eps = Episodes(4, hasFile: n => n <= 2, aired: n => n <= 2 ? T0.AddDays(-7) : T0.AddDays(7 * (n - 2)));
        One(Snap(T0.AddMinutes(-5), eps.Select(e => new SonarrEpisode { Id = e.Id, SeriesId = e.SeriesId, SeasonNumber = 1, EpisodeNumber = e.EpisodeNumber, AirDateUtc = e.AirDateUtc }).ToList()));
        var item = One(Snap(T0, eps, inJellyfin: [1, 2]));
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(Tab.Waiting, item.Tab);
        Assert.Equal(T0.AddDays(7), item.ExpectedRelease);
        Assert.Equal(2, item.Episodes.Count(e => e.Step == Step.Ready));
        Assert.Equal(2, item.Episodes.Count(e => e.Step == Step.WaitingForRelease));
    }

    [Fact]
    public void Whole_season_done_and_in_jellyfin_is_ready()
    {
        One(Snap(T0, Episodes(3), queue: [Rec(1, "A"), Rec(2, "B"), Rec(3, "C")]));
        var item = One(Snap(T0.AddMinutes(5), Episodes(3, hasFile: _ => true), inJellyfin: [1, 2, 3]));
        Assert.Equal(Step.Ready, item.Step);
        Assert.NotNull(item.ReadyAt);
    }

    [Fact]
    public void Arr_only_season_follows_only_the_episodes_it_downloads()
    {
        var item = One(Snap(T0, Episodes(10), requests: [], queue: [Rec(7, "E7")]));
        Assert.True(item.ArrOnly);
        Assert.Equal(7, Assert.Single(item.Episodes).EpisodeNumber);

        // After the import the queue is empty; the memory keeps the episode in view.
        item = One(Snap(T0.AddMinutes(3), Episodes(10, hasFile: n => n == 7), requests: [], inJellyfin: [7]));
        Assert.Equal(Step.Ready, item.Step);
        Assert.Equal(7, Assert.Single(item.Episodes).EpisodeNumber);
    }

    [Fact]
    public void Pending_season_request_waits_for_approval()
    {
        var item = One(Snap(T0, Episodes(6), requests: [Request(SeerrRequestStatus.Pending)]));
        Assert.Equal(Step.PendingApproval, item.Step);
        Assert.Equal(Tab.Requested, item.Tab);
    }

    [Fact]
    public void Series_already_in_jellyfin_means_no_placeholder()
    {
        var item = One(Snap(T0, Episodes(6), seriesInJellyfin: true));
        Assert.True(item.AlreadyInLibrary);
    }

    [Fact]
    public void Season_goes_when_request_and_series_are_deleted()
    {
        One(Snap(T0, Episodes(6)));
        var empty = new ServiceSnapshot { Now = T0.AddMinutes(1) };
        var result = Reconciler.Build(empty, _memory, new ReconcileOptions());
        Assert.Empty(result.Items);
        Assert.Single(result.Removed);
    }

    [Fact]
    public void Imported_episodes_keep_the_headline_off_searching()
    {
        One(Snap(T0, Episodes(6), queue: [Rec(3, "SAB3")], jobs: [new ClientDownload("SAB3", ClientKind.Sabnzbd, ClientPhase.Downloading, 0.5, 100, 50, null, null)]));
        var item = One(Snap(T0.AddMinutes(1), Episodes(6, hasFile: n => n == 3)));
        Assert.Equal(Step.WaitingForJellyfin, item.Step);
        Assert.Equal(Tab.Active, item.Tab);
    }

    [Fact]
    public void Season_whose_missing_episodes_sonarr_never_searched_is_missing()
    {
        var eps = Episodes(3, hasFile: n => n == 1);
        eps[1].LastSearchTime = null;
        eps[2].LastSearchTime = null;
        var s = Snap(T0, eps, inJellyfin: [1]);
        s.ArrRead.Add(ServiceNames.Sonarr);
        One(s);
        s.Now = T0.AddMinutes(11);
        var item = One(s);
        Assert.Equal(AttentionReason.Missing, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);

        eps[2].LastSearchTime = T0.AddMinutes(12); // one of them was searched: Sonarr works on it
        s.Now = T0.AddMinutes(13);
        item = One(s);
        Assert.Equal(AttentionReason.None, item.Attention);
        Assert.Equal(Tab.Active, item.Tab);
    }
}
