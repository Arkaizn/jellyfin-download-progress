using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class UnpackEstimatorTests
{
    private const long Gb = 1024L * 1024 * 1024;

    private static SabHistorySlot Slot(string id, long bytes, long seconds, string status = "Completed", params string[] stages) => new()
    {
        NzoId = id,
        Status = status,
        Bytes = bytes,
        PostprocTime = seconds,
        Completed = 1_700_000_000 + id.Length,
        StageLog = (stages.Length == 0 ? ["Source", "Download", "Unpack"] : stages).Select(n => new SabStage { Name = n }).ToList(),
    };

    private static UnpackEstimator New(string? path = null) => new(path, NullLogger<UnpackEstimator>.Instance);

    [Fact]
    public void No_number_with_fewer_than_three_jobs()
    {
        var e = New();
        e.Learn([Slot("a", Gb, 60), Slot("b", Gb, 60)]);
        Assert.Null(e.Remaining(Gb, TimeSpan.Zero));
    }

    [Fact]
    public void Failed_and_not_unpacked_jobs_are_not_learned()
    {
        var e = New();
        e.Learn([Slot("b", Gb, 60, status: "Failed"), Slot("c", Gb, 5, stages: ["Download"]), Slot("", Gb, 5)]);
        Assert.Equal(0, e.Count);
    }

    [Fact]
    public void One_long_repair_does_not_move_the_estimate()
    {
        var e = New();
        e.Learn([
            Slot("a", Gb, 60, stages: ["Download", "Repair", "Unpack"]), // quick check passed: SABnzbd still lists Repair
            Slot("bb", Gb, 60),
            Slot("ccc", Gb, 3600, stages: ["Download", "Repair", "Unpack"]), // a real, long repair
        ]);
        Assert.Equal(TimeSpan.FromSeconds(60), e.Remaining(Gb, TimeSpan.Zero));
    }

    [Fact]
    public void Estimate_is_the_median_pace_times_the_size_minus_time_spent()
    {
        var e = New();
        e.Learn([Slot("a", Gb, 60), Slot("bb", 2 * Gb, 240), Slot("ccc", Gb, 900)]); // 60, 120, 900 s/GB → 120
        Assert.Equal(TimeSpan.FromSeconds(240), e.Remaining(2 * Gb, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromSeconds(140), e.Remaining(2 * Gb, TimeSpan.FromSeconds(100)));
    }

    [Fact]
    public void A_late_unpack_still_shows_half_a_minute_not_zero()
    {
        var e = New();
        e.Learn([Slot("a", Gb, 60), Slot("bb", Gb, 60), Slot("ccc", Gb, 60)]);
        Assert.Equal(TimeSpan.FromSeconds(30), e.Remaining(Gb, TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void The_same_job_is_learned_once_and_history_survives_a_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"jdp-unpack-{Guid.NewGuid():N}.json");
        try
        {
            var e = New(path);
            var slots = new[] { Slot("a", Gb, 60), Slot("bb", Gb, 60), Slot("ccc", Gb, 60) };
            e.Learn(slots);
            e.Learn(slots);
            Assert.Equal(3, e.Count);
            Assert.Equal(3, New(path).Count);
            Assert.DoesNotContain("Unpack", File.ReadAllText(path), StringComparison.Ordinal); // sizes and times only
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_long_history_is_written_once_not_on_every_read()
    {
        var path = Path.Combine(Path.GetTempPath(), $"jdp-unpack-{Guid.NewGuid():N}.json");
        try
        {
            var e = New(path);
            var slots = Enumerable.Range(0, 25).Select(i => Slot(new string('x', i + 1), Gb, 60)).ToList();
            e.Learn(slots);
            Assert.Equal(20, e.Count);
            var written = File.GetLastWriteTimeUtc(path);
            File.SetLastWriteTimeUtc(path, written.AddHours(-1));
            e.Learn(slots);
            Assert.Equal(written.AddHours(-1), File.GetLastWriteTimeUtc(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_broken_history_file_starts_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), $"jdp-unpack-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, "{ not json");
        try
        {
            Assert.Equal(0, New(path).Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
