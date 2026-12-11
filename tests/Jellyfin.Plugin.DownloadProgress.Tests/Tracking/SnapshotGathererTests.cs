using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class SnapshotGathererTests
{
    private sealed class FakeApi : IServiceApi
    {
        public Dictionary<string, string> Responses { get; } = new(StringComparer.Ordinal);

        public List<string> Calls { get; } = [];

        public HashSet<ServiceKind> Down { get; } = [];

        public bool IsConfigured(ServiceKind service) => true;

        public Task<T> GetAsync<T>(ServiceKind service, string path, IEnumerable<KeyValuePair<string, string>>? query, CancellationToken cancellationToken)
        {
            var q = query?.ToList() ?? [];
            var mode = q.FirstOrDefault(p => p.Key == "mode").Value;
            var key = $"{service} {path}{(mode is null ? string.Empty : " " + mode)}";
            Calls.Add(key);
            if (Down.Contains(service))
            {
                throw new ServiceException(service, "connection refused", null);
            }

            if (!Responses.TryGetValue(key, out var file))
            {
                file = path.Contains("queue", StringComparison.Ordinal) ? "empty-queue"
                    : path.Contains("request", StringComparison.Ordinal) ? "empty-requests"
                    : path.StartsWith("/api/v1/movie/", StringComparison.Ordinal) || path.StartsWith("/api/v1/tv/", StringComparison.Ordinal) ? "empty-object"
                    : "empty-list";
            }

            var json = file switch
            {
                "empty-queue" => "{\"totalRecords\":0,\"records\":[]}",
                "empty-requests" => "{\"results\":[]}",
                "empty-list" => "[]",
                "empty-object" => "{}",
                _ => Fixtures.Read(file),
            };
            return Task.FromResult(Json.Parse<T>(json));
        }
    }

    private sealed class NoIndex : IJellyfinIndex
    {
        public IReadOnlyDictionary<string, Guid> Find(IReadOnlyCollection<int> movieTmdbIds, IReadOnlyCollection<int> seriesTvdbIds) =>
            new Dictionary<string, Guid>();
    }

    private static SnapshotGatherer Gatherer(FakeApi api) => new(api, new NoIndex(), TimeProvider.System, NullLogger<SnapshotGatherer>.Instance);

    [Fact]
    public async Task Idle_means_no_calls_to_download_clients()
    {
        var api = new FakeApi();
        var g = Gatherer(api);
        await g.FullAsync([], CancellationToken.None);
        Assert.DoesNotContain(api.Calls, c => c.StartsWith("Sabnzbd", StringComparison.Ordinal) || c.StartsWith("QBittorrent", StringComparison.Ordinal));
        api.Calls.Clear();
        await g.ClientsAsync(CancellationToken.None);
        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task Client_reads_touch_only_the_clients_and_only_torrents_in_the_queue()
    {
        var api = new FakeApi();
        api.Responses["Radarr /api/v3/queue"] = "movie-queue-downloading-downloading.json"; // a qBittorrent download
        var g = Gatherer(api);
        await g.FullAsync([], CancellationToken.None);
        api.Calls.Clear();

        await g.ClientsAsync(CancellationToken.None);
        Assert.Equal(["QBittorrent /api/v2/torrents/info"], api.Calls);
    }

    [Fact]
    public async Task A_failing_service_keeps_its_last_data_and_is_marked()
    {
        var api = new FakeApi();
        api.Responses["Radarr /api/v3/queue"] = "movie-queue-downloading-downloading.json";
        var g = Gatherer(api);
        var first = await g.FullAsync([], CancellationToken.None);
        Assert.Single(first.RadarrQueue);

        api.Down.Add(ServiceKind.Radarr);
        for (var i = 1; i < SnapshotGatherer.FailuresBeforeUnavailable; i++)
        {
            var slow = await g.FullAsync([], CancellationToken.None);
            Assert.Single(slow.RadarrQueue);
            Assert.DoesNotContain(ServiceNames.Radarr, slow.Unavailable); // a few slow answers are no outage
        }

        var second = await g.FullAsync([], CancellationToken.None);
        Assert.Single(second.RadarrQueue);
        Assert.Contains(ServiceNames.Radarr, second.Unavailable);

        api.Down.Clear();
        var third = await g.FullAsync([], CancellationToken.None);
        Assert.DoesNotContain(ServiceNames.Radarr, third.Unavailable);
    }

    [Fact]
    public void Sabnzbd_history_is_read_only_when_a_download_left_the_queue_or_every_15_seconds()
    {
        var now = DateTimeOffset.UtcNow;
        var queue = new SabQueueResponse { Queue = new SabQueueBody { Slots = [new SabQueueSlot { NzoId = "SABnzbd_nzo_a" }] } };
        ArrQueueRecord[] inQueue = [new() { Protocol = "usenet", DownloadId = "SABnzbd_nzo_a" }];
        ArrQueueRecord[] unpacking = [new() { Protocol = "usenet", DownloadId = "SABnzbd_nzo_a" }, new() { Protocol = "usenet", DownloadId = "SABnzbd_nzo_b" }];
        Assert.False(SnapshotGatherer.NeedsSabHistory(inQueue, queue, now.AddSeconds(-2), now));
        Assert.True(SnapshotGatherer.NeedsSabHistory(inQueue, queue, now.AddSeconds(-16), now));
        Assert.True(SnapshotGatherer.NeedsSabHistory(unpacking, queue, now.AddSeconds(-2), now));
    }

    [Fact]
    public async Task Grabs_from_the_history_are_reported_with_their_movie()
    {
        var api = new FakeApi();
        api.Responses["Radarr /api/v3/history/since"] = "radarr-history-grabbed.json";
        api.Responses["Radarr /api/v3/movie"] = "api-radarr-movies.json";
        var snap = await Gatherer(api).FullAsync([], CancellationToken.None);
        Assert.Contains("movie:9761", snap.RecentGrabs.Keys);
        Assert.Contains("Radarr /api/v3/movie", api.Calls); // the grabbed film is read in full, with its file state
    }
}
