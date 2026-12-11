using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public class ImportScansTests
{
    [Fact]
    public void Scans_again_after_1_2_5_10_30_minutes_then_hourly()
    {
        var waits = Enumerable.Range(1, 8).Select(ImportScans.Delay).Select(t => t.TotalMinutes).ToArray();
        Assert.Equal([1, 2, 5, 10, 30, 60, 60, 60], waits);
    }
}
