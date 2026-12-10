using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class CadenceTests
{
    [Fact]
    public void Nothing_downloading_means_no_client_polling_and_a_rare_full_read()
    {
        Assert.Null(Cadence.ClientEvery(active: false, watched: true));
        Assert.Null(Cadence.ClientEvery(active: false, watched: false));
        Assert.Equal(TimeSpan.FromMinutes(30), Cadence.FullEvery(false, true, false));
    }

    [Fact]
    public void Watched_downloads_poll_the_clients_every_second()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), Cadence.ClientEvery(true, true));
        Assert.Equal(TimeSpan.FromSeconds(30), Cadence.ClientEvery(true, false));
    }

    [Fact]
    public void Arr_apps_are_never_polled_continuously()
    {
        foreach (var active in new[] { true, false })
        {
            foreach (var watched in new[] { true, false })
            {
                foreach (var slow in new[] { true, false })
                {
                    Assert.True(Cadence.FullEvery(active, watched, slow) >= TimeSpan.FromMinutes(1));
                }
            }
        }
    }

    private static TrackedItem Card(Step step, AttentionReason attention = AttentionReason.None) => new() { Key = "k", Step = step, Attention = attention };

    [Fact]
    public void Stuck_queue_entries_do_not_count_as_active()
    {
        Assert.False(Cadence.IsActive([Card(Step.Importing, AttentionReason.ImportBlocked)]));
        Assert.False(Cadence.IsActive([Card(Step.Downloading, AttentionReason.DownloadFailed)]));
        Assert.False(Cadence.IsActive([Card(Step.Searching), Card(Step.Ready), Card(Step.WaitingForRelease)]));
        Assert.True(Cadence.IsActive([Card(Step.Downloading, AttentionReason.ClientUnavailable)]));
        Assert.True(Cadence.IsActive([Card(Step.Unpacking)]));
    }

    [Fact]
    public void Imported_titles_waiting_for_jellyfin_keep_full_reads_frequent()
    {
        Assert.True(Cadence.AwaitingJellyfin([Card(Step.WaitingForJellyfin)]));
        Assert.Equal(TimeSpan.FromMinutes(1), Cadence.FullEvery(active: false, watched: false, slowCards: false, awaitingJellyfin: true));
    }
}
