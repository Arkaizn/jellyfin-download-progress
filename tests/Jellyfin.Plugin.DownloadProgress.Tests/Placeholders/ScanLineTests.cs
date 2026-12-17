using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public class ScanLineTests
{
    private static readonly Guid Movies = Guid.Parse("f137a2dd21bbc1b99aa5c0f6bf02a805");
    private static readonly Guid Shows = Guid.Parse("a656b907eb3a73532e40e44b968d0225");
    private static readonly Guid Anime = Guid.Parse("0c41907140d802bb58430fed7e2cd79e");
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(10);

    /// <summary>Scans that run until the test ends them or they are cancelled.</summary>
    private sealed class Runs
    {
        private readonly Dictionary<Guid, TaskCompletionSource> _open = [];
        private readonly Dictionary<Guid, TaskCompletionSource> _started = [];

        public List<Guid> Order { get; } = [];

        public List<Guid> Cancelled { get; } = [];

        public Exception? Fail { get; set; }

        public async Task Run(Guid id, CancellationToken ct)
        {
            TaskCompletionSource open;
            lock (_open)
            {
                Order.Add(id);
                open = _open[id] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                Started(id).TrySetResult();
            }

            if (Fail is not null)
            {
                throw Fail;
            }

            await using var stop = ct.Register(() =>
            {
                lock (_open)
                {
                    Cancelled.Add(id);
                }

                open.TrySetCanceled(ct);
            });
            await open.Task;
        }

        public Task WaitStarted(Guid id) => Started(id).Task.WaitAsync(Soon);

        public void Finish(Guid id)
        {
            lock (_open)
            {
                _open[id].TrySetResult();
            }
        }

        private TaskCompletionSource Started(Guid id)
        {
            lock (_open)
            {
                return _started.TryGetValue(id, out var s) ? s : _started[id] = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    private static ScanLine Queue(Runs runs) => new(runs.Run, NullLogger.Instance);

    [Fact]
    public async Task Scans_run_one_at_a_time_in_the_order_they_were_started()
    {
        var runs = new Runs();
        using var q = Queue(runs);
        Assert.True(q.Start(Movies));
        Assert.True(q.Start(Shows));
        Assert.True(q.Start(Anime));
        Assert.False(q.Start(Shows)); // already waits
        await runs.WaitStarted(Movies);
        Assert.False(q.Start(Movies)); // already runs
        Assert.Equal(OwnScan.Running, q.State(Movies));
        Assert.Equal(OwnScan.Queued, q.State(Shows));
        Assert.Equal([Movies], runs.Order);

        runs.Finish(Movies);
        await runs.WaitStarted(Shows);
        Assert.Equal(OwnScan.None, q.State(Movies));
        runs.Finish(Shows);
        await runs.WaitStarted(Anime);
        runs.Finish(Anime);
        await q.Idle.WaitAsync(Soon);
        Assert.Equal([Movies, Shows, Anime], runs.Order);
        Assert.Equal(OwnScan.None, q.State(Anime));
        Assert.False(q.WasAborted(Movies));
    }

    [Fact]
    public async Task Aborting_the_running_scan_cancels_only_it_and_the_next_one_runs()
    {
        var runs = new Runs();
        using var q = Queue(runs);
        q.Start(Movies);
        q.Start(Shows);
        await runs.WaitStarted(Movies);

        Assert.True(q.Cancel(Movies));
        await runs.WaitStarted(Shows);
        Assert.Equal([Movies], runs.Cancelled);
        Assert.Equal(OwnScan.None, q.State(Movies));
        Assert.True(q.WasAborted(Movies));
        Assert.Equal(OwnScan.Running, q.State(Shows));
        Assert.False(q.WasAborted(Shows));

        runs.Finish(Shows);
        await q.Idle.WaitAsync(Soon);
        q.ForgetAborted(Shows);
        Assert.True(q.WasAborted(Movies));
        q.ForgetAborted(Movies); // Jellyfin scans it now: that scan does not end as "aborted"
        Assert.False(q.WasAborted(Movies));
        q.Cancel(Movies);
        Assert.True(q.Start(Movies)); // a scan after the abort runs normally
        Assert.False(q.WasAborted(Movies));
    }

    [Fact]
    public async Task Aborting_a_waiting_scan_takes_it_out_and_it_never_starts()
    {
        var runs = new Runs();
        using var q = Queue(runs);
        q.Start(Movies);
        q.Start(Shows);
        q.Start(Anime);
        await runs.WaitStarted(Movies);

        Assert.True(q.Cancel(Shows));
        Assert.Equal(OwnScan.None, q.State(Shows));
        Assert.True(q.WasAborted(Shows));
        runs.Finish(Movies);
        await runs.WaitStarted(Anime);
        runs.Finish(Anime);
        await q.Idle.WaitAsync(Soon);
        Assert.Equal([Movies, Anime], runs.Order);
        Assert.Empty(runs.Cancelled);
    }

    [Fact]
    public async Task An_abort_that_comes_too_late_or_for_a_scan_not_started_here_does_nothing()
    {
        var runs = new Runs();
        using var q = Queue(runs);
        Assert.False(q.Cancel(Movies));
        q.Start(Movies);
        await runs.WaitStarted(Movies);
        runs.Finish(Movies);
        await q.Idle.WaitAsync(Soon);
        Assert.False(q.Cancel(Movies)); // it just finished
        Assert.False(q.WasAborted(Movies));
        Assert.Empty(runs.Cancelled);
    }

    [Fact]
    public async Task A_running_scan_being_aborted_says_so_until_it_has_stopped()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var q = new ScanLine(
            async (_, ct) =>
            {
                started.SetResult();
                await gate.Task; // a provider call that does not stop at once
                ct.ThrowIfCancellationRequested();
            },
            NullLogger.Instance);
        q.Start(Movies);
        await started.Task.WaitAsync(Soon);
        Assert.True(q.Cancel(Movies));
        Assert.Equal(OwnScan.Aborting, q.State(Movies));
        Assert.False(q.Cancel(Movies)); // already told
        gate.SetResult();
        await q.Idle.WaitAsync(Soon);
        Assert.Equal(OwnScan.None, q.State(Movies));
        Assert.True(q.WasAborted(Movies));
    }

    [Fact]
    public async Task A_failing_scan_does_not_stop_the_next_one()
    {
        var runs = new Runs { Fail = new InvalidOperationException("provider broke") };
        using var q = Queue(runs);
        q.Start(Movies);
        await runs.WaitStarted(Movies);
        await q.Idle.WaitAsync(Soon);
        runs.Fail = null;
        Assert.True(q.Start(Shows));
        await runs.WaitStarted(Shows);
        Assert.False(q.WasAborted(Movies));
    }

    [Fact]
    public async Task Shutdown_cancels_the_running_scan_drops_the_waiting_ones_and_logs_no_error()
    {
        var runs = new Runs();
        var log = new Support.CapturingLogger<ScanLine>();
        var q = new ScanLine(runs.Run, log);
        q.Start(Movies);
        q.Start(Shows);
        await runs.WaitStarted(Movies);

        q.Dispose();
        await q.Idle.WaitAsync(Soon);
        Assert.Equal([Movies], runs.Order);
        Assert.Equal([Movies], runs.Cancelled);
        Assert.Empty(log.Lines);
        Assert.False(q.WasAborted(Movies)); // stopped by the shutdown, not by an admin
        Assert.False(q.Start(Anime));
    }
}
