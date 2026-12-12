using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public class LibraryScansTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Movies = Guid.Parse("f137a2dd21bbc1b99aa5c0f6bf02a805");
    private static readonly Guid Shows = Guid.Parse("a656b907eb3a73532e40e44b968d0225");

    [Fact]
    public void Active_libraries_carry_jellyfins_percent_and_when_they_started()
    {
        var since = new Dictionary<Guid, DateTimeOffset>();
        var scans = LibraryScans.Project([new(Movies, "Movies", "Active", 36), new(Shows, "Shows", "Idle", null)], since, T0);
        Assert.Equal(new LibraryScan(Movies, "Movies", true, 36, T0), scans[0]);
        Assert.Equal(new LibraryScan(Shows, "Shows", false, null, null), scans[1]);

        scans = LibraryScans.Project([new(Movies, "Movies", "Active", 80), new(Shows, "Shows", "Idle", null)], since, T0.AddSeconds(4));
        Assert.Equal(T0, scans[0].Since); // the start stays
    }

    [Fact]
    public void A_scan_started_here_shows_before_jellyfin_reports_it_and_ends_when_idle()
    {
        var since = new Dictionary<Guid, DateTimeOffset> { [Movies] = T0 };
        Assert.True(LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(1))[0].Scanning);
        Assert.True(LibraryScans.Project([new(Movies, "Movies", "Queued", null)], since, T0.AddSeconds(2))[0].Scanning);
        var done = LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(9))[0];
        Assert.False(done.Scanning);
        Assert.Empty(since);
    }

    [Fact]
    public void A_scan_without_a_percent_is_still_scanning()
    {
        var scan = LibraryScans.Project([new(Movies, "Movies", "Active", null)], new Dictionary<Guid, DateTimeOffset>(), T0)[0];
        Assert.True(scan.Scanning);
        Assert.Null(scan.Percent);
    }
}
