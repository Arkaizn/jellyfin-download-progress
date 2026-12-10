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
}
