using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

/// <summary>States captured from the test stack by test/spike/states_probe.py.</summary>
public class CapturedStatesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 22, 0, 0, TimeSpan.Zero);

    private static List<TrackedItem> FromRadarrQueue(string file, IEnumerable<ClientDownload>? jobs = null)
    {
        var queue = Json.Parse<ArrQueuePage>(Fixtures.Read(file));
        var movies = queue.Records.Where(r => r.MovieId is not null).Select(r => r.MovieId!.Value).Distinct()
            .ToDictionary(id => id, id => new RadarrMovie { Id = id, TmdbId = 1000 + id, Title = "Film " + id, IsAvailable = true });
        var s = new ServiceSnapshot
        {
            Now = Now,
            Movies = movies,
            RadarrQueue = queue.Records,
            Jobs = (jobs ?? []).ToDictionary(j => j.DownloadId),
        };
        return Reconciler.Build(s, new Dictionary<string, ItemMemory>(), new ReconcileOptions()).Items.ToList();
    }

    [Fact]
    public void Sample_refused_as_import_pending_with_warning_needs_attention()
    {
        var items = FromRadarrQueue("queue-radarr-importpending-sample.json");
        var bbb = items.Single(i => i.Downloads.Any(d => d.ReleaseTitle!.StartsWith("Big.Buck.Bunny", StringComparison.Ordinal)));
        Assert.Equal(AttentionReason.ImportBlocked, bbb.Attention);
        Assert.Equal("Sample", bbb.AttentionDetail);
    }

    [Fact]
    public void Release_without_the_movie_needs_attention_also_with_its_client_job()
    {
        var job = new ClientDownload("0A253B93-64E2-433C-922D-B7CEC5758BD1", ClientKind.Sabnzbd, ClientPhase.Completed, 1, 68588283, 0, null, null);
        var item = Assert.Single(FromRadarrQueue("queue-radarr-importpending-notfound.json", [job]));
        Assert.Equal(AttentionReason.ImportBlocked, item.Attention);
        Assert.Contains("was not found in the grabbed release", item.AttentionDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void Manual_import_required_needs_attention_with_the_reason()
    {
        var items = FromRadarrQueue("queue-radarr-importblocked-manual.json");
        Assert.Contains(items, i => i.Attention == AttentionReason.ImportBlocked
            && i.AttentionDetail!.Contains("Manual Import required", StringComparison.Ordinal));
    }

    [Fact]
    public void Stopped_torrent_shows_paused_from_the_queue_and_from_qbittorrent()
    {
        var jobs = ClientDownloadMapper.FromQbittorrent(Json.Parse<List<QbitTorrent>>(Fixtures.Read("qbit-torrents-stoppedDL.json")));
        Assert.Equal(ClientPhase.Paused, Assert.Single(jobs).Value.Phase);

        var withoutClient = FromRadarrQueue("queue-radarr-torrent-stopped.json");
        Assert.Contains(withoutClient, i => i.Step == Step.Paused);
        var withClient = FromRadarrQueue("queue-radarr-torrent-stopped.json", jobs.Values);
        Assert.Contains(withClient, i => i.Step == Step.Paused && !i.SlowUpdates);
    }

    [Fact]
    public void Paused_sabnzbd_job_is_paused()
    {
        var jobs = ClientDownloadMapper.FromSabnzbd(Json.Parse<SabQueueResponse>(Fixtures.Read("sab-queue-job-paused.json")), null);
        Assert.Contains(jobs.Values, j => j.Phase == ClientPhase.Paused);
    }

    [Fact]
    public void Extracting_is_unpacking()
    {
        var jobs = ClientDownloadMapper.FromSabnzbd(null, Json.Parse<SabHistoryResponse>(Fixtures.Read("sab-history-Extracting.json")));
        Assert.Contains(jobs.Values, j => j.Phase == ClientPhase.Unpacking);
    }

    [Fact]
    public void Season_pack_is_one_download_on_one_card()
    {
        var queue = Json.Parse<ArrQueuePage>(Fixtures.Read("queue-sonarr-pack.json"));
        var episodes = Json.Parse<List<SonarrEpisode>>(Fixtures.Read("sonarr-episodes-pack.json"));
        var seriesId = queue.Records[0].SeriesId!.Value;
        var s = new ServiceSnapshot
        {
            Now = Now,
            Series = new Dictionary<int, SonarrSeries> { [seriesId] = new() { Id = seriesId, TvdbId = 170551, Title = "Pioneer One" } },
            Episodes = new Dictionary<int, IReadOnlyList<SonarrEpisode>> { [seriesId] = episodes },
            SonarrQueue = queue.Records,
        };
        var item = Assert.Single(Reconciler.Build(s, new Dictionary<string, ItemMemory>(), new ReconcileOptions()).Items);
        var dl = Assert.Single(item.Downloads);
        Assert.Equal(queue.Records.Count, dl.QueueIds.Count);
        Assert.True(queue.Records.Count > 1);
        Assert.Equal(queue.Records[0].Size, item.TotalBytes);
    }

    [Fact]
    public void Seerr_request_list_parses_every_status()
    {
        var page = Json.Parse<SeerrRequestPage>(Fixtures.Read("seerr-requests-mixed.json"));
        Assert.Contains(page.Results, r => r.Status == SeerrRequestStatus.Declined);
        Assert.Contains(page.Results, r => r.Status == SeerrRequestStatus.Approved);
        Assert.All(page.Results, r => Assert.NotNull(r.Media));
    }
}
