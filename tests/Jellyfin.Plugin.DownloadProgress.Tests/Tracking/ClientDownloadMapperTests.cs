using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class ClientDownloadMapperTests
{
    private static Dictionary<string, ClientDownload> Sab(string? queue, string? history) =>
        ClientDownloadMapper.FromSabnzbd(
            queue is null ? null : Json.Parse<SabQueueResponse>(Fixtures.Read(queue)),
            history is null ? null : Json.Parse<SabHistoryResponse>(Fixtures.Read(history)));

    private static Dictionary<string, ClientDownload> Qbit(string file) =>
        ClientDownloadMapper.FromQbittorrent(Json.Parse<List<QbitTorrent>>(Fixtures.Read(file)));

    [Fact]
    public void Sab_queue_downloading_has_progress_sizes_and_eta()
    {
        var job = Assert.Single(Sab("sab-queue-Downloading.json", null)).Value;
        Assert.StartsWith("7A40372C", job.DownloadId, StringComparison.Ordinal);
        Assert.Equal(ClientPhase.Downloading, job.Phase);
        Assert.Equal(0.12, job.Progress, 3);
        Assert.Equal((long)(46.87 * 1024 * 1024), job.TotalBytes);
        Assert.Equal((long)(40.96 * 1024 * 1024), job.LeftBytes);
        Assert.Equal(TimeSpan.FromSeconds(7), job.Eta);
    }

    [Theory]
    [InlineData("sab-history-Verifying.json", ClientPhase.Verifying, 4.0 / 9)]
    [InlineData("sab-history-Repairing.json", ClientPhase.Repairing, 1.0)]
    [InlineData("sab-history-Completed.json", ClientPhase.Completed, 1.0)]
    [InlineData("sab-history-Failed.json", ClientPhase.Failed, 0.0)]
    public void Sab_history_states(string file, ClientPhase phase, double progress)
    {
        var job = Sab(null, file).Values.First();
        Assert.Equal(phase, job.Phase);
        Assert.Equal(progress, job.Progress, 3);
        Assert.Null(job.Eta);
    }

    [Fact]
    public void Sab_failure_text_is_kept_as_detail()
    {
        var job = Sab(null, "sab-history-Failed.json").Values.First();
        Assert.StartsWith("Aborted", job.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Sab_history_wins_over_queue_for_the_same_job()
    {
        // Glass Half is in the queue fixture (downloading) and the failed history fixture.
        var jobs = Sab("sab-queue-Downloading.json", "sab-history-Failed.json");
        var job = jobs.Values.Single(j => j.DownloadId.StartsWith("7A40372C", StringComparison.Ordinal));
        Assert.Equal(ClientPhase.Failed, job.Phase);
    }

    [Fact]
    public void Paused_queue_pauses_its_jobs()
    {
        var q = Json.Parse<SabQueueResponse>(Fixtures.Read("sab-queue-Downloading.json"));
        q.Queue.Paused = true;
        Assert.Equal(ClientPhase.Paused, ClientDownloadMapper.FromSabnzbd(q, null).Values.Single().Phase);
    }

    [Fact]
    public void Qbit_keys_are_upper_case_hashes_like_the_arr_download_id()
    {
        var jobs = Qbit("qbit-torrents-downloading.json");
        Assert.Contains("A10898028FDDD47AA163229D9618775F25DC7984", jobs.Keys);
        var dl = jobs["A10898028FDDD47AA163229D9618775F25DC7984"];
        Assert.Equal(ClientPhase.Downloading, dl.Phase);
        Assert.Equal(344064, dl.LeftBytes);
        Assert.Null(dl.Eta); // qBittorrent reported 0
    }

    [Theory]
    [InlineData("qbit-torrents-stalledDL.json", "4FF89367131721A19BF13332B08F83822B9B6A32", ClientPhase.Stalled)]
    [InlineData("qbit-torrents-stalledUP.json", "4FF89367131721A19BF13332B08F83822B9B6A32", ClientPhase.Completed)]
    [InlineData("qbit-torrents-checkingResumeData.json", "C645B1716E543E311D88FE8C5DDBD55C6209AFA2", ClientPhase.Verifying)]
    public void Qbit_states(string file, string hash, ClientPhase phase) => Assert.Equal(phase, Qbit(file)[hash].Phase);

    [Theory]
    [InlineData("stoppedDL", 0.4, ClientPhase.Paused)]
    [InlineData("pausedDL", 0.4, ClientPhase.Paused)]
    [InlineData("stoppedUP", 1.0, ClientPhase.Completed)]
    [InlineData("missingFiles", 0.4, ClientPhase.Failed)]
    [InlineData("queuedDL", 0.0, ClientPhase.Queued)]
    [InlineData("somethingNew", 1.0, ClientPhase.Completed)]
    public void Qbit_state_names(string state, double progress, ClientPhase phase) =>
        Assert.Equal(phase, ClientDownloadMapper.QbitPhase(state, progress));

    [Theory]
    [InlineData("0:00:07", 7)]
    [InlineData("1:02:03", 3723)]
    [InlineData("00:08:12", 492)]
    [InlineData("1.02:00:00", 93600)]
    [InlineData("2:01:00:00", 176400)]
    [InlineData("0:00:00", null)]
    [InlineData("", null)]
    [InlineData("soon", null)]
    public void Clock_parsing(string text, int? seconds) =>
        Assert.Equal(seconds is null ? null : TimeSpan.FromSeconds(seconds.Value), ClientDownloadMapper.ParseClock(text));
}
