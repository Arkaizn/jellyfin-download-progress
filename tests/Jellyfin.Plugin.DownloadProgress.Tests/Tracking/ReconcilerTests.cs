using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ReconcilerTests
{
    private const int Tmdb = 133701;
    private const int MovieId = 7;
    private const string Alice = "fc38b7bd08fc45a7bd1e66842125bce1";
    private const string Bob = "0b2a9c5e6d7f4e1a9b3c2d1e0f9a8b7c";
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly string Key = ItemKeys.Movie(Tmdb);

    private readonly Dictionary<string, ItemMemory> _memory = new(StringComparer.Ordinal);
    private readonly ReconcileOptions _options = new();

    private static SeerrRequest Request(int id, SeerrRequestStatus status, string user = Alice, string type = "movie", int? tvdb = null, params int[] seasons) => new()
    {
        Id = id,
        Status = status,
        Type = type,
        Media = new SeerrMedia { TmdbId = type == "movie" ? Tmdb : 33050, TvdbId = tvdb, Status = SeerrMediaStatus.Processing },
        RequestedBy = new SeerrUser { Id = id, JellyfinUserId = user, DisplayName = user == Alice ? "alice" : "bob" },
        Seasons = seasons.Select(n => new SeerrSeason { SeasonNumber = n, Status = status }).ToList(),
    };

    private static RadarrMovie Movie(bool available = true, bool hasFile = false) => new()
    {
        Id = MovieId, TmdbId = Tmdb, Title = "Tears of Steel", Year = 2012, IsAvailable = available, HasFile = hasFile,
        RootFolderPath = "/media/movies", QualityProfileId = 1, LastSearchTime = T0.AddDays(-400),
    };

    private static ArrQueueRecord Record(string downloadId, string state = "downloading", string status = "downloading", double size = 100, double left = 60, int? movieId = MovieId) => new()
    {
        Id = downloadId.GetHashCode(StringComparison.Ordinal), MovieId = movieId, DownloadId = downloadId, TrackedDownloadState = state,
        Status = status, Size = size, Sizeleft = left, Title = "Tears.of.Steel.2012.1080p.WEB-DL.x264-JDPTEST", Indexer = "Fake Usenet",
        Protocol = "usenet", DownloadClient = "SABnzbd", Timeleft = "00:01:00",
    };

    private static ClientDownload Job(string id, ClientPhase phase, double progress = 0.5, string? detail = null) =>
        new(id, ClientKind.Sabnzbd, phase, progress, 1000, (long)(1000 * (1 - progress)), TimeSpan.FromSeconds(30), detail);

    private static ServiceSnapshot Snap(DateTimeOffset now, IEnumerable<SeerrRequest>? requests = null, RadarrMovie? movie = null,
        IEnumerable<ArrQueueRecord>? queue = null, IEnumerable<ClientDownload>? jobs = null, bool inJellyfin = false, params string[] unavailable) => new()
    {
        Now = now,
        Requests = (requests ?? []).ToList(),
        Movies = movie is null ? new Dictionary<int, RadarrMovie>() : new Dictionary<int, RadarrMovie> { [movie.Id] = movie },
        RadarrQueue = (queue ?? []).ToList(),
        Jobs = (jobs ?? []).ToDictionary(j => j.DownloadId),
        InJellyfin = inJellyfin ? new Dictionary<string, Guid> { [Key] = Guid.Parse("11111111-2222-3333-4444-555555555555") } : new Dictionary<string, Guid>(),
        Titles = new Dictionary<string, TitleInfo> { [Key] = new("Tears of Steel", 2012, "/poster.jpg", null) },
        Unavailable = new HashSet<string>(unavailable, StringComparer.Ordinal),
    };

    private ReconcileResult Run(ServiceSnapshot s) => Reconciler.Build(s, _memory, _options);

    private TrackedItem One(ServiceSnapshot s) => Assert.Single(Run(s).Items);

    [Fact]
    public void Pending_request_is_on_the_requested_tab_with_its_requester()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Pending)]));
        Assert.Equal(Step.PendingApproval, item.Step);
        Assert.Equal(Tab.Requested, item.Tab);
        Assert.Equal("Tears of Steel", item.Title);
        Assert.Equal("/poster.jpg", item.PosterPath);
        Assert.Equal(Guid.ParseExact(Alice, "N"), Assert.Single(item.Requesters).JellyfinUserId);
        Assert.False(item.ArrOnly);
    }

    [Fact]
    public void Approved_and_released_without_a_download_is_searching_then_not_found_after_30_days()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie()));
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(AttentionReason.None, item.Attention);
        Assert.Equal(T0, item.SearchingSince); // Radarr gave no "added" date: the plugin's own first sight

        item = One(Snap(T0.AddDays(29), [Request(1, SeerrRequestStatus.Approved)], Movie()));
        Assert.Equal(AttentionReason.None, item.Attention); // no more "needs attention" after a day
        Assert.Equal(Tab.Active, item.Tab);

        var s = Snap(T0.AddDays(30), [Request(1, SeerrRequestStatus.Approved)], Movie());
        item = One(s);
        Assert.Equal(AttentionReason.NoReleaseFound, item.Attention);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.True(item.NotFound);
        var alerts = DownloadProgress.Notifications.AlertPlanner.Plan([item], _memory, s.Now);
        Assert.DoesNotContain(alerts, a => a.Kind == DownloadProgress.Notifications.AlertKind.Attention); // a slow state, no push
    }

    [Fact]
    public void Not_found_clock_starts_when_radarr_added_the_film_or_when_it_came_out()
    {
        // added 40 days ago, out for years: not found on first sight
        var movie = Movie();
        movie.Added = T0.AddDays(-40);
        movie.DigitalRelease = T0.AddYears(-3);
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie));
        Assert.Equal(Tab.Active, item.Tab);
        Assert.True(item.NotFound);
        Assert.Equal(T0.AddDays(-40), item.SearchingSince);

        // added long ago, but only out on digital 10 days ago: still a normal search
        _memory.Clear();
        movie.Added = T0.AddDays(-200);
        movie.DigitalRelease = T0.AddDays(-10);
        movie.InCinemas = T0.AddDays(-100);
        item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie));
        Assert.Equal(Tab.Active, item.Tab);
        Assert.Equal(T0.AddDays(-10), item.SearchingSince);

        // the threshold is a setting
        _memory.Clear();
        _options.NotFoundAfter = TimeSpan.FromDays(7);
        Assert.True(One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie)).NotFound);
    }

    [Fact]
    public void Not_found_title_marked_waiting_moves_to_waiting_and_unmonitored_stays_on_requested()
    {
        var movie = Movie();
        movie.Added = T0.AddDays(-60);
        One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie));
        _memory[Key].WaitingUntil = T0.AddDays(180);
        var item = One(Snap(T0.AddMinutes(1), [Request(1, SeerrRequestStatus.Approved)], movie));
        Assert.Equal(Tab.Waiting, item.Tab);
        Assert.Equal(T0.AddDays(180), item.RetryAt);

        // nothing searches for an unmonitored film: that is "not searching", not "not found"
        _memory[Key].WaitingUntil = null;
        movie.Monitored = false;
        var s = Snap(T0.AddHours(1), [Request(1, SeerrRequestStatus.Approved)], movie);
        s.ArrRead.Add(ServiceNames.Radarr);
        item = One(s);
        Assert.Equal(AttentionReason.NotMonitored, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);

        // request deleted and monitoring off ("Remove request"): the card goes
        Assert.Empty(Run(Snap(T0.AddHours(2), [], movie)).Items);
    }

    [Fact]
    public void Approved_film_radarr_does_not_have_says_nothing_searches_once_radarr_was_read()
    {
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)]);
        var item = One(s);
        Assert.Equal(AttentionReason.None, item.Attention); // Radarr never read: no claim

        s = Snap(T0.AddMinutes(5), [Request(1, SeerrRequestStatus.Approved)]);
        s.ArrRead.Add(ServiceNames.Radarr);
        Assert.Equal(AttentionReason.None, One(s).Attention); // Seerr may still be sending it

        s = Snap(T0.AddHours(30), [Request(1, SeerrRequestStatus.Approved)]);
        s.ArrRead.Add(ServiceNames.Radarr);
        item = One(s);
        Assert.Equal(AttentionReason.NotInArr, item.Attention); // replaces "no release found"
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(Tab.Requested, item.Tab);
        Assert.Contains("Radarr does not have", item.AttentionDetail, StringComparison.Ordinal);
        var alerts = DownloadProgress.Notifications.AlertPlanner.Plan([item], _memory, s.Now);
        Assert.DoesNotContain(alerts, a => a.Kind == DownloadProgress.Notifications.AlertKind.Attention); // a setup state, not a push

        s = Snap(T0.AddHours(31), [Request(1, SeerrRequestStatus.Approved)], unavailable: ServiceNames.Radarr);
        s.ArrRead.Add(ServiceNames.Radarr);
        Assert.NotEqual(AttentionReason.NotInArr, One(s).Attention); // Radarr down: absence means nothing
    }

    [Fact]
    public void Unmonitored_film_says_nothing_searches()
    {
        var movie = Movie();
        movie.Monitored = false;
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie);
        s.ArrRead.Add(ServiceNames.Radarr);
        One(s);
        s.Now = T0.AddHours(1);
        var item = One(s);
        Assert.Equal(AttentionReason.NotMonitored, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);
        Assert.Empty(AdminActions.BulkTargets([item], AdminAction.SearchAgain, Tab.Requested));
    }

    [Fact]
    public void Approved_but_not_released_waits_with_the_release_date()
    {
        var movie = Movie(available: false);
        movie.DigitalRelease = T0.AddDays(40);
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie));
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(Tab.Waiting, item.Tab);
        Assert.Equal(T0.AddDays(40), item.ExpectedRelease);
    }

    [Fact]
    public void Download_in_sabnzbd_uses_the_client_progress()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.25)]));
        Assert.Equal(Step.Downloading, item.Step);
        Assert.Equal(0.25, item.Progress, 3);
        Assert.Equal(750, item.LeftBytes);
        Assert.False(item.SlowUpdates);
        var dl = Assert.Single(item.Downloads);
        Assert.Equal(ClientKind.Sabnzbd, dl.Client);
        Assert.Equal("Fake Usenet", dl.Indexer);
    }

    [Fact]
    public void Download_in_a_client_the_plugin_does_not_read_uses_the_queue_and_says_so()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("NZBGET1", size: 200, left: 50)]));
        Assert.Equal(Step.Downloading, item.Step);
        Assert.Equal(0.75, item.Progress, 3);
        Assert.True(item.SlowUpdates);
        Assert.Equal(TimeSpan.FromMinutes(1), item.Eta);
    }

    [Theory]
    [InlineData(ClientPhase.Queued, Step.Grabbed)]
    [InlineData(ClientPhase.Paused, Step.Paused)]
    [InlineData(ClientPhase.Verifying, Step.Verifying)]
    [InlineData(ClientPhase.Repairing, Step.Repairing)]
    [InlineData(ClientPhase.Unpacking, Step.Unpacking)]
    [InlineData(ClientPhase.Moving, Step.Importing)]
    [InlineData(ClientPhase.Completed, Step.Importing)]
    public void Client_phases_map_to_steps(ClientPhase phase, Step step)
    {
        Assert.Equal(step, One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("SAB1")], [Job("SAB1", phase)])).Step);
    }

    [Fact]
    public void Unpacking_shows_no_time_without_history()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Unpacking)]));
        Assert.Null(item.Eta);
    }

    [Theory]
    [InlineData(ClientPhase.Verifying)]
    [InlineData(ClientPhase.Repairing)]
    public void Repair_shows_no_time_even_with_history(ClientPhase phase)
    {
        _options.UnpackEstimate = (_, _) => TimeSpan.FromMinutes(3);
        Assert.Null(One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("SAB1")], [Job("SAB1", phase)])).Eta);
    }

    [Fact]
    public void Unpacking_estimate_counts_from_when_unpacking_started()
    {
        var spent = new List<TimeSpan>();
        _options.UnpackEstimate = (bytes, elapsed) =>
        {
            spent.Add(elapsed);
            return TimeSpan.FromMinutes(5) - elapsed;
        };
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Unpacking)]));
        var item = One(Snap(T0.AddMinutes(2), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Unpacking)]));
        Assert.Equal([TimeSpan.Zero, TimeSpan.FromMinutes(2)], spent);
        Assert.Equal(TimeSpan.FromMinutes(3), item.Eta);
    }

    [Fact]
    public void Blocked_import_needs_attention_with_the_arr_reason()
    {
        var rec = Record("SAB1", state: "importBlocked", status: "completed", left: 0);
        rec.StatusMessages.Add(new ArrStatusMessage { Title = "x.mkv", Messages = ["Sample"] });
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [rec], [Job("SAB1", ClientPhase.Completed, 1)]));
        Assert.Equal(Step.Importing, item.Step);
        Assert.Equal(AttentionReason.ImportBlocked, item.Attention);
        Assert.Equal("Sample", item.AttentionDetail);
        Assert.Equal(Tab.Active, item.Tab);
    }

    [Fact]
    public void Failure_stays_after_radarr_drops_the_download_until_a_new_one_starts()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        var item = One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Failed, 0.3, "Aborted, cannot be completed")]));
        Assert.Equal(AttentionReason.DownloadFailed, item.Attention);
        Assert.Equal("Aborted, cannot be completed", item.AttentionDetail);

        item = One(Snap(T0.AddMinutes(1), [req], Movie())); // Radarr removed it, history only
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(AttentionReason.DownloadFailed, item.Attention);

        item = One(Snap(T0.AddMinutes(2), [req], Movie(), [Record("SAB2")], [Job("SAB2", ClientPhase.Downloading)]));
        Assert.Equal(AttentionReason.None, item.Attention);
        Assert.Null(_memory[Key].FailedAt);
    }

    [Fact]
    public void Import_then_jellyfin_then_ready_then_gone_after_retention()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));

        var item = One(Snap(T0.AddMinutes(1), [req], Movie(hasFile: true)));
        Assert.Equal(Step.WaitingForJellyfin, item.Step);
        Assert.Equal(AttentionReason.None, item.Attention);

        item = One(Snap(T0.AddMinutes(20), [req], Movie(hasFile: true)));
        Assert.Equal(AttentionReason.NotInJellyfin, item.Attention);

        item = One(Snap(T0.AddMinutes(21), [req], Movie(hasFile: true), inJellyfin: true));
        Assert.Equal(Step.Ready, item.Step);
        Assert.Equal(Tab.Ready, item.Tab);
        Assert.Equal(T0.AddMinutes(21), item.ReadyAt);
        Assert.NotNull(item.JellyfinItemId);

        // Seerr marks it available and the request leaves the open list: the Ready card stays for 24 h.
        item = One(Snap(T0.AddHours(5), [], Movie(hasFile: true), inJellyfin: true));
        Assert.Equal(Step.Ready, item.Step);
        Assert.Equal(Guid.ParseExact(Alice, "N"), Assert.Single(item.Requesters).JellyfinUserId);

        var gone = Run(Snap(T0.AddHours(25), [], Movie(hasFile: true), inJellyfin: true));
        Assert.Empty(gone.Items);
        Assert.Equal(Key, Assert.Single(gone.Removed).Key);
        Assert.Empty(_memory);
    }

    [Fact]
    public void Declined_or_deleted_before_finishing_removes_the_item_and_returns_its_memory()
    {
        One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie()));
        _memory[Key].PlaceholderPath = "/data/placeholders/movies/Tears of Steel (2012)";
        var result = Run(Snap(T0.AddMinutes(1), [], null));
        Assert.Empty(result.Items);
        Assert.Equal("/data/placeholders/movies/Tears of Steel (2012)", Assert.Single(result.Removed).PlaceholderPath);
    }

    [Fact]
    public void Two_requesters_share_one_card()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved), Request(2, SeerrRequestStatus.Approved, Bob)], Movie()));
        Assert.Equal(2, item.Requesters.Count);
        Assert.Equal([1, 2], item.SeerrRequestIds);
    }

    [Fact]
    public void Unlinked_seerr_user_has_no_jellyfin_id()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved, "not-a-jellyfin-id")], Movie()));
        Assert.Null(Assert.Single(item.Requesters).JellyfinUserId);
    }

    [Fact]
    public void Arr_only_download_is_followed_and_old_content_is_ignored()
    {
        var item = One(Snap(T0, null, Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));
        Assert.True(item.ArrOnly);
        Assert.Equal(T0, item.FirstSeen);
        Assert.Empty(item.Requesters);

        _memory.Clear();
        Assert.Empty(Run(Snap(T0, [Request(1, SeerrRequestStatus.Completed)], Movie(hasFile: true), inJellyfin: true)).Items);
    }

    [Fact]
    public void A_grab_that_finished_before_any_read_still_gets_a_card()
    {
        // Radarr grabbed and imported within seconds: the queue never showed it, the history did.
        var s = Snap(T0, null, Movie(hasFile: true));
        Assert.Empty(Run(s).Items); // without the history: old content

        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        var item = One(s);
        Assert.True(item.ArrOnly);
        Assert.True(item.Step >= Step.WaitingForJellyfin);
        Assert.False(item.AlreadyInLibrary);
    }

    [Fact]
    public void A_failure_removed_before_any_read_still_needs_attention_once()
    {
        // The NZB failed within seconds; Radarr dropped it from its queue and SABnzbd before a read saw it.
        var req = Request(1, SeerrRequestStatus.Approved);
        var s = Snap(T0, [req], Movie());
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        s.RecentFailures = new Dictionary<string, string> { [Key] = "SAB1" };
        var item = One(s);
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(AttentionReason.DownloadFailed, item.Attention);

        // The next download starts: the failure is over, and the same history entry does not bring it back.
        Assert.Equal(AttentionReason.None, One(Snap(T0.AddMinutes(1), [req], Movie(), [Record("SAB2")], [Job("SAB2", ClientPhase.Downloading)])).Attention);
        s = Snap(T0.AddMinutes(2), [req], Movie());
        s.RecentFailures = new Dictionary<string, string> { [Key] = "SAB1" };
        Assert.Equal(AttentionReason.None, One(s).Attention);
    }

    [Fact]
    public void A_fast_download_keeps_its_card_between_the_queue_and_the_import()
    {
        var grabbed = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        var s = Snap(T0, null, Movie(), [Record("QB1")], [Job("QB1", ClientPhase.Completed, 1)]);
        s.RecentGrabs = grabbed;
        Assert.Single(Run(s).Items);

        s = Snap(T0.AddSeconds(3), null, Movie()); // left the queue, not imported yet
        s.RecentGrabs = grabbed;
        Assert.Single(Run(s).Items);

        s = Snap(T0.AddSeconds(6), null, Movie(hasFile: true), inJellyfin: true);
        s.RecentGrabs = grabbed;
        Assert.Equal(Step.Ready, One(s).Step);
    }

    [Fact]
    public void A_deleted_request_does_not_come_back_from_the_history()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        var s = Snap(T0, [req], Movie());
        s.RecentFailures = new Dictionary<string, string> { [Key] = "SAB1" };
        Assert.Equal(AttentionReason.DownloadFailed, One(s).Attention);

        // The admin deletes the request and the film; Radarr still lists the film for one more read, and its
        // history keeps the grab and the failure for a few minutes.
        Assert.Empty(Run(Snap(T0.AddSeconds(10))).Items);
        s = Snap(T0.AddSeconds(20), null, Movie());
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        s.RecentFailures = new Dictionary<string, string> { [Key] = "SAB1" };
        Assert.Empty(Run(s).Items);
        Assert.False(_memory.ContainsKey(Key));

        // Added again and grabbed after the removal: that is a new download to follow.
        s = Snap(T0.AddMinutes(1), null, Movie(hasFile: true));
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0.AddSeconds(50) };
        Assert.Single(Run(s).Items);
    }

    [Fact]
    public void Deleted_and_grabbed_again_in_the_same_second_is_followed()
    {
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie());
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        Assert.Single(Run(s).Items);

        // Deleted in Radarr and added again at once: the read that drops the old item already lists the old grab.
        s = Snap(T0.AddSeconds(10));
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0 };
        Assert.Empty(Run(s).Items);

        // The new grab is older than the removal (same second, clocks of two apps) but newer than the old grab.
        s = Snap(T0.AddSeconds(10.5), null, Movie());
        s.RecentGrabs = new Dictionary<string, DateTimeOffset> { [Key] = T0.AddSeconds(9.9) };
        Assert.Single(Run(s).Items);
    }

    [Fact]
    public void Queue_entries_without_a_root_folder_get_it_from_the_title_folder()
    {
        // Radarr's queue embeds the movie without rootFolderPath; only /api/v3/movie fills it in.
        var fromQueue = Movie();
        fromQueue.RootFolderPath = null;
        fromQueue.Path = "/media/anime-movies/Tears of Steel (2012)";
        var item = One(Snap(T0, null, fromQueue, [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));
        Assert.Equal("/media/anime-movies", item.RootFolder);
    }

    [Theory]
    [InlineData("/media/movies", "/media/other/X (2001)", "/media/movies")]
    [InlineData(null, "/media/movies/X (2001)/", "/media/movies")]
    [InlineData(null, @"D:\Media\Movies\X (2001)", @"D:\Media\Movies")]
    [InlineData(null, "X (2001)", null)]
    [InlineData(null, null, null)]
    public void Root_folder_of_a_title(string? reported, string? path, string? expected)
        => Assert.Equal(expected, Reconciler.RootOf(reported, path));

    [Fact]
    public void Upgrade_of_a_title_in_the_library_gets_no_placeholder_flag()
    {
        var item = One(Snap(T0, null, Movie(hasFile: true), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)], inJellyfin: true));
        Assert.True(item.AlreadyInLibrary);
        Assert.True(_memory[Key].AlreadyInLibrary);
    }

    [Fact]
    public void Waiting_mark_holds_until_the_retry_date_or_an_early_release()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie()));
        _memory[Key].WaitingUntil = T0.AddDays(20);

        var item = One(Snap(T0.AddDays(1), [req], Movie()));
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(T0.AddDays(20), item.RetryAt);

        item = One(Snap(T0.AddDays(2), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));
        Assert.Equal(Step.Downloading, item.Step);
        Assert.Null(_memory[Key].WaitingUntil);
    }

    [Fact]
    public void Restart_keeps_alert_flags_ready_time_and_waiting_marks()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));
        One(Snap(T0.AddMinutes(2), [req], Movie(hasFile: true), inJellyfin: true));
        _memory[Key].ReadyAlertSent = true;

        const int Other = 9761;
        var waitingKey = ItemKeys.Movie(Other);
        _memory[waitingKey] = new ItemMemory { Key = waitingKey, FirstSeen = T0, WaitingUntil = T0.AddDays(30) };

        var json = JsonSerializer.Serialize(_memory);
        var restored = JsonSerializer.Deserialize<Dictionary<string, ItemMemory>>(json)!;
        var otherMovie = new RadarrMovie { Id = 8, TmdbId = Other, Title = "Elephants Dream", Year = 2006, IsAvailable = true };
        var s = Snap(T0.AddMinutes(10), [], Movie(hasFile: true), inJellyfin: true);
        s.Movies = new Dictionary<int, RadarrMovie> { [MovieId] = Movie(hasFile: true), [8] = otherMovie };
        s.Requests = [new SeerrRequest { Id = 5, Status = SeerrRequestStatus.Approved, Type = "movie", Media = new SeerrMedia { TmdbId = Other } }];
        var items = Reconciler.Build(s, restored, _options).Items;

        var ready = items.Single(i => i.Key == Key);
        Assert.Equal(Step.Ready, ready.Step);
        Assert.Equal(T0.AddMinutes(2), ready.ReadyAt);
        Assert.True(restored[Key].ReadyAlertSent);
        var waiting = items.Single(i => i.Key == waitingKey);
        Assert.Equal(Step.WaitingForRelease, waiting.Step);
        Assert.Equal(T0.AddDays(30), waiting.RetryAt);
    }

    [Fact]
    public void Unreachable_client_and_radarr_show_as_attention_without_dropping_the_card()
    {
        var item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)], false, ServiceNames.Sabnzbd));
        Assert.Equal(AttentionReason.ClientUnavailable, item.Attention);
        Assert.Equal(Step.Downloading, item.Step);

        item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], Movie(), null, null, false, ServiceNames.Radarr));
        Assert.Equal(AttentionReason.ArrUnavailable, item.Attention);
    }

    [Fact]
    public void Progress_alone_does_not_change_the_saved_memory()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.2)]));
        var before = JsonSerializer.Serialize(_memory);
        One(Snap(T0.AddSeconds(1), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.6)]));
        Assert.Equal(before, JsonSerializer.Serialize(_memory));
    }

    [Fact]
    public void Failed_download_without_a_request_stays_visible_after_radarr_drops_it()
    {
        One(Snap(T0, null, Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Failed, 0.3, "Aborted")]));
        var item = One(Snap(T0.AddMinutes(1), null, Movie()));
        Assert.Equal(AttentionReason.DownloadFailed, item.Attention);
        Assert.True(item.ArrOnly);
        Assert.Empty(Run(Snap(T0.AddHours(25), null, Movie())).Items);
    }

    [Fact]
    public void Ready_film_deleted_from_radarr_leaves_instead_of_searching_again()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.5)]));
        var item = One(Snap(T0.AddSeconds(30), [req], Movie(hasFile: true), inJellyfin: true));
        Assert.Equal(Step.Ready, item.Step);
        Assert.Empty(Run(Snap(T0.AddMinutes(1), null, null)).Items);
    }

    [Fact]
    public void Bars_go_on_the_placeholder_and_on_a_real_title_already_in_jellyfin()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        var placeholder = Guid.NewGuid();
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.2)]));
        _memory[Key].PlaceholderItemIds = [placeholder];
        var item = One(Snap(T0.AddSeconds(1), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.3)]));
        Assert.Equal([placeholder], item.BarItemIds);

        // Upgrade: the film is already in Jellyfin, so its own poster carries the bar.
        var upgrade = One(Snap(T0.AddSeconds(2), [req], Movie(hasFile: true), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, 0.4)], inJellyfin: true));
        Assert.Contains(Guid.Parse("11111111-2222-3333-4444-555555555555"), upgrade.BarItemIds);
        Assert.NotNull(Projection.Card(upgrade, Guid.Empty, isAdmin: false).BarItemIds);
    }

    [Fact]
    public void Approved_film_not_in_radarr_yet_sits_at_approved_on_active()
    {
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)]);
        s.ArrRead.Add(ServiceNames.Radarr);
        var item = One(s);
        Assert.Equal(Step.Approved, item.Step);
        Assert.Equal(AttentionReason.None, item.Attention);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.Null(item.SearchingSince);

        s.Now = T0.AddMinutes(11); // Seerr had its time: only in Seerr now
        item = One(s);
        Assert.Equal(AttentionReason.NotInArr, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);
    }

    [Fact]
    public void Monitored_film_radarr_never_searched_is_missing_on_requested_without_an_alert()
    {
        var movie = Movie();
        movie.LastSearchTime = null;
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie);
        s.ArrRead.Add(ServiceNames.Radarr);
        Assert.Equal(AttentionReason.None, One(s).Attention); // Radarr may still start its search on add

        s.Now = T0.AddMinutes(11);
        var item = One(s);
        Assert.Equal(AttentionReason.Missing, item.Attention);
        Assert.True(item.NotSearched);
        Assert.Equal(Tab.Requested, item.Tab);
        Assert.Contains("never searched", item.AttentionDetail, StringComparison.Ordinal);
        var alerts = DownloadProgress.Notifications.AlertPlanner.Plan([item], _memory, s.Now);
        Assert.DoesNotContain(alerts, a => a.Kind == DownloadProgress.Notifications.AlertKind.Attention);

        movie.LastSearchTime = T0.AddMinutes(12); // "Search" ran
        s.Now = T0.AddMinutes(13);
        item = One(s);
        Assert.Equal(AttentionReason.None, item.Attention);
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(Tab.Active, item.Tab);
    }

    [Fact]
    public void Download_without_new_bytes_for_30_minutes_shows_no_progress()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        TrackedItem At(int minutes, double progress) =>
            One(Snap(T0.AddMinutes(minutes), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading, progress)]));

        Assert.False(At(0, 0.4).NoProgress);
        Assert.False(At(29, 0.4).NoProgress);
        var stuck = At(30, 0.4);
        Assert.True(stuck.NoProgress);
        Assert.Equal(AttentionReason.None, stuck.Attention); // a warning on the card, not a new alert
        Assert.True(Projection.Card(stuck, Guid.Empty, isAdmin: false).NoProgress);
        Assert.False(At(31, 0.5).NoProgress); // bytes moved again
    }

    [Fact]
    public void Paused_download_never_shows_no_progress()
    {
        var req = Request(1, SeerrRequestStatus.Approved);
        One(Snap(T0, [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Paused, 0.4)]));
        var item = One(Snap(T0.AddHours(2), [req], Movie(), [Record("SAB1")], [Job("SAB1", ClientPhase.Paused, 0.4)]));
        Assert.False(item.NoProgress);
        Assert.Empty(_options.ProgressSeen);
    }

    [Fact]
    public void Steps_are_saved_by_name_and_old_numbers_still_read()
    {
        // 0.3 wrote steps as numbers, before "Approved" existed: 1 was Searching, 3 Grabbed, 11 Ready
        const string Old = """{"Key":"movie:1","StepTimes":{"1":"2026-12-01T12:00:00+00:00","3":"2026-12-01T13:00:00+00:00"},"Last":{"Key":"movie:1","Step":11}}""";
        var mem = JsonSerializer.Deserialize<ItemMemory>(Old)!;
        Assert.Equal([Step.Searching, Step.Grabbed], mem.StepTimes.Keys.Order());
        Assert.Equal(Step.Ready, mem.Last!.Step);

        var json = JsonSerializer.Serialize(mem);
        Assert.Contains("\"Searching\":", json, StringComparison.Ordinal);
        Assert.Contains("\"Step\":\"Ready\"", json, StringComparison.Ordinal);
        Assert.Equal(Step.Ready, JsonSerializer.Deserialize<ItemMemory>(json)!.Last!.Step);
    }

    private TrackedItem Waiting(RadarrMovie? movie, TitleInfo? title = null)
    {
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie);
        if (title is not null)
        {
            s.Titles = new Dictionary<string, TitleInfo> { [Key] = title };
        }

        return One(s);
    }

    private static TitleInfo Title(DateTimeOffset? cinema = null, DateTimeOffset? digital = null, DateTimeOffset? physical = null) =>
        new("Tears of Steel", 2012, "/poster.jpg", cinema, null, digital, physical);

    [Fact]
    public void A_film_is_expected_on_its_digital_release_even_when_the_physical_or_cinema_date_is_earlier()
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(5);
        movie.PhysicalRelease = T0.AddDays(30);
        movie.DigitalRelease = T0.AddDays(40);
        var item = Waiting(movie);
        Assert.Equal(T0.AddDays(40), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Digital, item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(5), item.CinemaRelease);
    }

    [Fact]
    public void A_film_without_a_digital_date_is_expected_on_its_physical_release()
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(-20);
        movie.PhysicalRelease = T0.AddDays(30);
        var item = Waiting(movie);
        Assert.Equal(T0.AddDays(30), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Physical, item.ExpectedReleaseKind);
    }

    [Theory]
    [InlineData(20)]
    [InlineData(-20)]
    public void A_film_with_only_a_cinema_date_has_no_expected_release(int cinemaInDays)
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(cinemaInDays);
        var item = Waiting(movie);
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Null(item.ExpectedRelease);
        Assert.Null(item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(cinemaInDays), item.CinemaRelease);
    }

    [Fact]
    public void A_film_already_out_at_home_that_still_waits_has_no_date_and_no_cinema_date()
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(-90);
        movie.DigitalRelease = T0.AddDays(-5);
        movie.PhysicalRelease = T0.AddDays(20); // digital is out: the later disc is not waited for
        _options.EstimateAfterDays = 200;
        var item = Waiting(movie);
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Null(item.ExpectedRelease);
        Assert.Null(item.ExpectedReleaseKind);
        Assert.Null(item.CinemaRelease);
    }

    [Fact]
    public void The_estimate_is_the_cinema_date_plus_the_days_only_when_switched_on_and_still_ahead()
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(-20);
        Assert.Null(Waiting(movie).ExpectedRelease); // off by default

        _options.EstimateAfterDays = 60;
        var item = Waiting(movie);
        Assert.Equal(T0.AddDays(40), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Estimated, item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(-20), item.CinemaRelease);

        _options.EstimateAfterDays = 10; // the estimate has passed: no date, the cinema date stays
        item = Waiting(movie);
        Assert.Null(item.ExpectedRelease);
        Assert.Null(item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(-20), item.CinemaRelease);

        _options.EstimateAfterDays = 60; // a real date wins over the estimate
        movie.DigitalRelease = T0.AddDays(75);
        item = Waiting(movie);
        Assert.Equal(T0.AddDays(75), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Digital, item.ExpectedReleaseKind);
    }

    [Fact]
    public void A_film_only_in_seerr_uses_seerrs_digital_then_physical_date_and_never_its_cinema_date()
    {
        var item = Waiting(null, Title(cinema: T0.AddDays(10), digital: T0.AddDays(50), physical: T0.AddDays(45)));
        Assert.Equal(T0.AddDays(50), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Digital, item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(10), item.CinemaRelease);

        _memory.Clear();
        item = Waiting(null, Title(cinema: T0.AddDays(10), physical: T0.AddDays(45)));
        Assert.Equal(T0.AddDays(45), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Physical, item.ExpectedReleaseKind);

        _memory.Clear();
        item = Waiting(null, Title(cinema: T0.AddDays(10)));
        Assert.Null(item.ExpectedRelease);
        Assert.Equal(T0.AddDays(10), item.CinemaRelease);
    }

    [Fact]
    public void A_digital_date_from_radarr_or_seerr_beats_a_physical_date_from_either()
    {
        var movie = Movie(available: false);
        movie.InCinemas = T0.AddDays(3);
        var item = Waiting(movie, Title(cinema: T0.AddDays(4), digital: T0.AddDays(50)));
        Assert.Equal(T0.AddDays(50), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Digital, item.ExpectedReleaseKind);
        Assert.Equal(T0.AddDays(3), item.CinemaRelease);

        movie.PhysicalRelease = T0.AddDays(30); // Radarr's disc date does not beat Seerr's digital date
        item = Waiting(movie, Title(digital: T0.AddDays(50)));
        Assert.Equal(T0.AddDays(50), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Digital, item.ExpectedReleaseKind);

        movie.DigitalRelease = T0.AddDays(60); // Radarr's own digital date before Seerr's
        item = Waiting(movie, Title(digital: T0.AddDays(50), physical: T0.AddDays(20)));
        Assert.Equal(T0.AddDays(60), item.ExpectedRelease);

        movie.DigitalRelease = null; // no digital date anywhere: Radarr's physical before Seerr's
        item = Waiting(movie, Title(physical: T0.AddDays(20)));
        Assert.Equal(T0.AddDays(30), item.ExpectedRelease);
        Assert.Equal(ReleaseKinds.Physical, item.ExpectedReleaseKind);
    }

    [Fact]
    public void A_film_past_its_cinema_day_without_a_home_date_keeps_waiting_for_90_days()
    {
        var movie = Movie();
        movie.Added = T0.AddDays(-200);
        movie.InCinemas = T0.AddDays(-10);
        var item = Waiting(movie);
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(Tab.Waiting, item.Tab);
        Assert.Equal(T0.AddDays(-10), item.CinemaRelease);
        Assert.Null(item.ExpectedRelease);
        Assert.Null(item.SearchingSince);
        Assert.False(item.NotFound);
        Assert.Equal(AttentionReason.None, item.Attention);

        movie.InCinemas = T0.AddDays(20); // not in cinemas yet, though Radarr calls it available
        item = Waiting(movie);
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(T0.AddDays(20), item.CinemaRelease);

        movie.InCinemas = null; // the cinema date from Seerr counts as well
        item = Waiting(movie, Title(cinema: T0.AddDays(-10)));
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(T0.AddDays(-10), item.CinemaRelease);

        movie.InCinemas = T0.AddDays(-10); // a release turned up: the normal flow
        item = One(Snap(T0, [Request(1, SeerrRequestStatus.Approved)], movie, [Record("SAB1")], [Job("SAB1", ClientPhase.Downloading)]));
        Assert.Equal(Step.Downloading, item.Step);

        item = One(Snap(T0, [Request(1, SeerrRequestStatus.Pending)], movie)); // a pending request still asks for approval
        Assert.Equal(Step.PendingApproval, item.Step);

        _memory.Clear();
        movie.InCinemas = T0.AddDays(-91); // the 90 days are over: a normal search, counted from their end
        item = Waiting(movie);
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(Tab.Active, item.Tab);
        Assert.Equal(T0.AddDays(-1), item.SearchingSince);
        Assert.False(item.NotFound);

        movie.InCinemas = T0.AddDays(-90).Add(-_options.NotFoundAfter).AddHours(1);
        Assert.False(Waiting(movie).NotFound);
        movie.InCinemas = T0.AddDays(-90).Add(-_options.NotFoundAfter); // not found only that long after the 90 days
        item = Waiting(movie);
        Assert.Equal(Step.Searching, item.Step);
        Assert.True(item.NotFound);
    }

    [Fact]
    public void A_film_with_a_home_date_keeps_its_search_clock_at_that_date()
    {
        var movie = Movie();
        movie.Added = T0.AddDays(-200);
        movie.InCinemas = T0.AddDays(-91);
        movie.DigitalRelease = T0.AddDays(-40);
        var item = Waiting(movie);
        Assert.Equal(T0.AddDays(-40), item.SearchingSince);
        Assert.True(item.NotFound);
    }

    [Fact]
    public void In_the_90_days_a_film_radarr_does_not_monitor_or_never_searched_or_that_failed_says_so()
    {
        RadarrMovie CinemaOnly()
        {
            var m = Movie();
            m.Added = T0.AddDays(-200);
            m.InCinemas = T0.AddDays(-10);
            return m;
        }

        TrackedItem After(RadarrMovie m, Action? between = null)
        {
            _memory.Clear();
            var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)], m);
            s.ArrRead.Add(ServiceNames.Radarr);
            One(s);
            between?.Invoke();
            s.Now = T0.AddHours(1); // Radarr had its time
            return One(s);
        }

        var item = After(CinemaOnly());
        Assert.Equal(Step.WaitingForRelease, item.Step); // nothing to say: it waits
        Assert.Equal(AttentionReason.None, item.Attention);

        var unmonitored = CinemaOnly();
        unmonitored.Monitored = false;
        item = After(unmonitored);
        Assert.Equal(AttentionReason.NotMonitored, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);

        var neverSearched = CinemaOnly();
        neverSearched.LastSearchTime = null;
        item = After(neverSearched);
        Assert.Equal(AttentionReason.Missing, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);

        item = After(CinemaOnly(), () => _memory[Key].FailedAt = T0.AddMinutes(1));
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(AttentionReason.DownloadFailed, item.Attention);

        // a film not yet in cinemas (Radarr: not available) waits as before, whatever else is true
        var early = Movie(available: false);
        early.InCinemas = T0.AddDays(20);
        early.Monitored = false;
        item = After(early);
        Assert.Equal(Step.WaitingForRelease, item.Step);
        Assert.Equal(AttentionReason.None, item.Attention);
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void A_film_with_a_home_date_that_radarr_calls_available_is_searched(bool radarrDigital, bool radarrPhysical, bool seerrDigital, bool seerrPhysical)
    {
        DateTimeOffset? past = T0.AddDays(-3);
        var movie = Movie();
        movie.InCinemas = T0.AddDays(-10);
        movie.DigitalRelease = radarrDigital ? past : null;
        movie.PhysicalRelease = radarrPhysical ? past : null;
        var item = Waiting(movie, Title(digital: seerrDigital ? past : null, physical: seerrPhysical ? past : null));
        Assert.Equal(Step.Searching, item.Step);
        Assert.Equal(Tab.Active, item.Tab);
    }

    [Fact]
    public void A_film_past_its_cinema_day_that_radarr_does_not_have_does_not_wait()
    {
        var s = Snap(T0, [Request(1, SeerrRequestStatus.Approved)]);
        s.Titles = new Dictionary<string, TitleInfo> { [Key] = Title(cinema: T0.AddDays(-10)) };
        s.ArrRead.Add(ServiceNames.Radarr);
        var item = One(s);
        Assert.Equal(Step.Approved, item.Step);
        Assert.Equal(Tab.Active, item.Tab);

        s.Now = T0.AddMinutes(11);
        item = One(s);
        Assert.Equal(AttentionReason.NotInArr, item.Attention);
        Assert.Equal(Tab.Requested, item.Tab);
    }
}
