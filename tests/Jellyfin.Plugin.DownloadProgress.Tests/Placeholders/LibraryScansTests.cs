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
        Assert.True(LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(1), _ => OwnScan.Queued)[0].Scanning);
        Assert.True(LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(2), _ => OwnScan.Running)[0].Scanning);
        var done = LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(3), _ => OwnScan.None)[0]; // over: idle at once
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

    [Fact]
    public void Only_scans_started_here_can_be_aborted_and_say_whether_they_wait_or_stop()
    {
        var own = new Dictionary<Guid, OwnScan> { [Movies] = OwnScan.Running };
        IReadOnlyList<LibraryScan> Now(string movies, string shows, bool full = false) => LibraryScans.Project(
            [new(Movies, "Movies", movies, null), new(Shows, "Shows", shows, null)], new Dictionary<Guid, DateTimeOffset>(), T0, id => own.GetValueOrDefault(id), null, full);

        var scans = Now("Active", "Active"); // Shows was started in Jellyfin's own menu
        Assert.True(scans[0].CanAbort);
        Assert.False(scans[1].CanAbort);
        Assert.False(scans[1].FullScan);

        own[Movies] = OwnScan.Queued; // waits here: Jellyfin still calls it idle
        scans = Now("Idle", "Idle");
        Assert.True(scans[0] is { Scanning: true, Queued: true, CanAbort: true });
        Assert.False(scans[1].Scanning);

        own[Movies] = OwnScan.Aborting;
        Assert.True(Now("Active", "Idle")[0] is { Scanning: true, Aborting: true, CanAbort: false });

        own[Movies] = OwnScan.Running; // Jellyfin's scan of everything runs beside it: only that one is marked
        scans = Now("Active", "Active", full: true);
        Assert.True(scans[0] is { CanAbort: true, FullScan: false });
        Assert.True(scans[1] is { CanAbort: false, FullScan: true });
        Assert.False(Now("Active", "Idle", full: true)[1].FullScan);
    }

    [Fact]
    public void An_aborted_scan_is_idle_at_once_and_says_so_until_it_is_started_again()
    {
        var since = new Dictionary<Guid, DateTimeOffset> { [Movies] = T0 };
        var scan = LibraryScans.Project([new(Movies, "Movies", "Idle", null)], since, T0.AddSeconds(1), _ => OwnScan.None, _ => true)[0];
        Assert.True(scan is { Scanning: false, Aborted: true, CanAbort: false }); // no "started a moment ago" after an abort
        Assert.False(LibraryScans.Project([new(Movies, "Movies", "Active", 10)], since, T0.AddSeconds(2), _ => OwnScan.Running, _ => false)[0].Aborted);
    }

    [Fact]
    public void The_scan_dto_carries_the_abort_flags()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new LibraryScan(Movies, "Movies", true, 36, T0, CanAbort: true));
        Assert.Contains("\"CanAbort\":true", json, StringComparison.Ordinal);
        foreach (var flag in new[] { "Queued", "Aborting", "Aborted", "FullScan" })
        {
            Assert.Contains($"\"{flag}\":false", json, StringComparison.Ordinal);
        }
    }
}
