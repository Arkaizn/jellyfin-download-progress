using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Webhooks;
using MediaBrowser.Controller.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>One published state of all cards.</summary>
/// <param name="Version">Increases on every change (ETag).</param>
/// <param name="Items">Cards.</param>
/// <param name="Unavailable">Services that did not answer.</param>
public sealed record TrackingState(long Version, IReadOnlyList<TrackedItem> Items, IReadOnlySet<string> Unavailable);

/// <summary>
/// Runs the tracking loop. Cadence: a full read (Seerr, Radarr, Sonarr, clients, Jellyfin) at start, after every
/// webhook (again 10 s and 40 s later, as the arr queue lags), after admin actions, and as a slow safety net;
/// client-only reads every second while someone watches and downloads run, every 30 s when nobody watches,
/// and none when nothing is downloading. Radarr/Sonarr are never polled continuously.
/// </summary>
public sealed class TrackingService : IHostedService, IWebhookSink, IDisposable
{
    private static readonly TimeSpan[] AfterWebhook = [TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(40)];

    private readonly SnapshotGatherer _gatherer;
    private readonly UnpackEstimator? _unpack;
    private readonly Dictionary<string, RemovedItem> _recentlyRemoved = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BytesSeen> _progressSeen = new(StringComparer.Ordinal);
    private readonly TrackingStore _store;
    private readonly ViewerRegistry _viewers;
    private readonly IConfigProvider _config;
    private readonly IServerConfigurationManager? _serverConfig;
    private readonly TimeProvider _time;
    private readonly ILogger<TrackingService> _logger;
    private readonly SemaphoreSlim _wake = new(0);
    private readonly Lock _lock = new();
    private readonly SortedSet<DateTimeOffset> _fullAt = [];
    private CancellationTokenSource? _stop;
    private Task? _loop;
    private Dictionary<string, ItemMemory> _memory = new(StringComparer.Ordinal);
    private string _lastSignature = string.Empty;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackingService"/> class.
    /// </summary>
    /// <param name="gatherer">Gatherer.</param>
    /// <param name="store">State store.</param>
    /// <param name="viewers">Viewers.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="unpack">Unpack estimator (optional in tests).</param>
    /// <param name="serverConfig">Jellyfin's configuration, for the metadata country (optional in tests).</param>
    public TrackingService(SnapshotGatherer gatherer, TrackingStore store, ViewerRegistry viewers, IConfigProvider config, TimeProvider time, ILogger<TrackingService> logger, UnpackEstimator? unpack = null, IServerConfigurationManager? serverConfig = null)
    {
        _serverConfig = serverConfig;
        _unpack = unpack;
        _gatherer = gatherer;
        _store = store;
        _viewers = viewers;
        _config = config;
        _time = time;
        _logger = logger;
        _viewers.FirstViewer += (_, _) => Wake();
    }

    /// <summary>Raised after every reconcile, on the loop thread (placeholders and alerts hook in here).</summary>
    public event EventHandler<ReconcileResult>? Reconciled;

    /// <summary>Gets the current state.</summary>
    public TrackingState Current { get; private set; } = new(0, [], new HashSet<string>());

    /// <summary>Gets the number of full reads done (diagnostics and tests).</summary>
    public long FullReads { get; private set; }

    /// <summary>Gets a value indicating whether the last full read reached every configured service (cleanup needs that).</summary>
    public bool LastFullReadComplete { get; private set; }

    /// <summary>Gets the number of client-only reads done.</summary>
    public long ClientReads { get; private set; }

    /// <inheritdoc />
    public void Accept(WebhookSource source, string body)
    {
        // The body is untrusted: any call only means "look again". Only its event type is read, as a hint that a
        // title was deleted in Radarr/Sonarr; what is gone is decided from Radarr/Sonarr's own answer afterwards.
        if (source is WebhookSource.Radarr or WebhookSource.Sonarr && Webhooks.WebhookEvents.DeletedTitle(body) is { } title)
        {
            _deletes[title] = _time.GetUtcNow();
        }

        RequestFullRead(followUps: true);
    }

    /// <summary>Gets the titles Radarr or Sonarr said were deleted (movie or series key), with when.</summary>
    public IReadOnlyDictionary<string, DateTimeOffset> ArrDeletes => _deletes;

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> _deletes = new(StringComparer.Ordinal);

    /// <summary>Forgets the deletes Radarr/Sonarr reported before <paramref name="before"/>.</summary>
    /// <param name="before">Cut-off (<see cref="DateTimeOffset.MaxValue"/>: all).</param>
    public void ForgetArrDeletes(DateTimeOffset before)
    {
        foreach (var (key, at) in _deletes)
        {
            if (at < before)
            {
                _deletes.TryRemove(key, out _);
            }
        }
    }

    /// <summary>Asks for a full read now (after admin actions), optionally with follow-ups for the lagging arr queue.</summary>
    /// <param name="followUps">Also read again 10 s and 40 s later.</param>
    public void RequestFullRead(bool followUps = false)
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            foreach (var delay in followUps ? AfterWebhook : AfterWebhook[..1])
            {
                _fullAt.Add(now + delay);
            }
        }

        Wake();
    }

    /// <summary>Runs <paramref name="change"/> on an item's memory under the loop's lock, then asks for a full read.</summary>
    /// <param name="key">Item key.</param>
    /// <param name="change">Change.</param>
    /// <returns>Whether the item exists.</returns>
    public bool UpdateMemory(string key, Action<ItemMemory> change) => UpdateMemory(key, change, readAgain: true);

    /// <summary>Runs <paramref name="change"/> on an item's memory under the loop's lock.</summary>
    /// <param name="key">Item key.</param>
    /// <param name="change">Change.</param>
    /// <param name="readAgain">Ask for a full read afterwards.</param>
    /// <returns>Whether the item exists.</returns>
    public bool UpdateMemory(string key, Action<ItemMemory> change, bool readAgain)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_lock)
        {
            if (!_memory.TryGetValue(key, out var mem))
            {
                return false;
            }

            change(mem);
            _store.Save(_memory);
        }

        if (readAgain)
        {
            RequestFullRead();
        }

        return true;
    }

    /// <summary>Gets the placeholder folders the memory knows (cleanup keeps these).</summary>
    /// <returns>Folders.</returns>
    public IReadOnlyList<string> KnownPlaceholders()
    {
        lock (_lock)
        {
            return _memory.Values.Where(m => m.PlaceholderPath is not null).Select(m => m.PlaceholderPath!).ToList();
        }
    }

    /// <summary>Forgets every placeholder the memory knows (after they were all removed on purpose).</summary>
    public void ForgetPlaceholders()
    {
        lock (_lock)
        {
            foreach (var m in _memory.Values)
            {
                m.PlaceholderPath = null;
                m.PlaceholderItemIds = [];
            }

            _store.Save(_memory);
        }
    }

    /// <summary>Clears and returns the waiting marks whose retry date has come.</summary>
    /// <param name="now">Now.</param>
    /// <returns>Their item keys.</returns>
    public IReadOnlyList<string> TakeDueRetries(DateTimeOffset now)
    {
        lock (_lock)
        {
            var due = _memory.Values.Where(m => m.WaitingUntil is { } u && u <= now).ToList();
            foreach (var m in due)
            {
                m.WaitingUntil = null;
            }

            return due.Select(m => m.Key).ToList();
        }
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _memory = _store.Load();
            _fullAt.Add(_time.GetUtcNow());
        }

        _stop = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_stop is null || _loop is null)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);
        try
        {
            await _loop.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        lock (_lock)
        {
            _store.Save(_memory);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop?.Dispose();
        _wake.Dispose();
    }

    /// <summary>Runs one cycle (also used by tests).</summary>
    /// <param name="full">Full read, else clients only.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    internal async Task CycleAsync(bool full, CancellationToken cancellationToken)
    {
        List<ItemMemory> known;
        lock (_lock)
        {
            known = [.. _memory.Values];
        }

        _gatherer.Region = _serverConfig?.Configuration.MetadataCountryCode;
        var snapshot = full
            ? await _gatherer.FullAsync(known, cancellationToken).ConfigureAwait(false)
            : await _gatherer.ClientsAsync(cancellationToken).ConfigureAwait(false);
        if (full)
        {
            FullReads++;
            LastFullReadComplete = snapshot.Unavailable.Count == 0 && snapshot.FailedReads.Count == 0;
        }
        else
        {
            ClientReads++;
        }

        var cfg = _config.Current;
        var options = new ReconcileOptions
        {
            ReadyRetention = TimeSpan.FromHours(Math.Max(1, cfg.ReadyRetentionHours)),
            NotFoundAfter = TimeSpan.FromDays(Math.Clamp(cfg.NotFoundAfterDays, 1, 365)),
            UnpackEstimate = _unpack is null ? null : _unpack.Remaining,
            RecentlyRemoved = _recentlyRemoved,
            ProgressSeen = _progressSeen,
            EstimateAfterDays = cfg.EstimateDigitalRelease ? Math.Clamp(cfg.EstimateDigitalAfterDays, 1, 365) : null,
        };
        ReconcileResult result;
        lock (_lock)
        {
            result = Reconciler.Build(snapshot, _memory, options);
            result = result with { Alerts = Notifications.AlertPlanner.Plan(result.Items, _memory, snapshot.Now) };
            _store.Save(_memory);
        }

        foreach (var gone in result.Removed)
        {
            _logger.LogInformation("Stopped following {Key}", gone.Key);
        }

        var signature = Signature(result.Items, snapshot.Unavailable);
        if (signature != _lastSignature)
        {
            _lastSignature = signature;
            Current = new TrackingState(Current.Version + 1, result.Items, snapshot.Unavailable.ToHashSet(StringComparer.Ordinal));
        }

        try
        {
            Reconciled?.Invoke(this, result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "A tracking listener failed");
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var lastFull = DateTimeOffset.MinValue;
        var lastClients = DateTimeOffset.MinValue;
        while (!ct.IsCancellationRequested)
        {
            var now = _time.GetUtcNow();
            var items = Current.Items;
            var active = Cadence.IsActive(items);
            var watched = _viewers.HasViewers;
            var fullEvery = Cadence.FullEvery(active, watched, items.Any(i => i.SlowUpdates), Cadence.AwaitingJellyfin(items));
            var clientEvery = Cadence.ClientEvery(active, watched);

            bool fullDue;
            DateTimeOffset nextFull;
            lock (_lock)
            {
                fullDue = _fullAt.Count > 0 && _fullAt.Min <= now;
                if (fullDue)
                {
                    _fullAt.RemoveWhere(t => t <= now);
                }

                nextFull = _fullAt.Count > 0 ? _fullAt.Min : DateTimeOffset.MaxValue;
            }

            fullDue |= now - lastFull >= fullEvery;
            try
            {
                if (fullDue)
                {
                    await CycleAsync(true, ct).ConfigureAwait(false);
                    lastFull = lastClients = _time.GetUtcNow();
                }
                else if (clientEvery is { } every && now - lastClients >= every)
                {
                    await CycleAsync(false, ct).ConfigureAwait(false);
                    lastClients = _time.GetUtcNow();
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Tracking cycle failed");
            }

            now = _time.GetUtcNow();
            var next = lastFull + fullEvery;
            if (nextFull < next)
            {
                next = nextFull;
            }

            if (clientEvery is { } ce && lastClients + ce < next)
            {
                next = lastClients + ce;
            }

            var wait = next - now;
            if (wait < TimeSpan.FromMilliseconds(50))
            {
                wait = TimeSpan.FromMilliseconds(50);
            }

            try
            {
                await _wake.WaitAsync(wait, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void Wake()
    {
        if (_wake.CurrentCount == 0)
        {
            _wake.Release();
        }
    }

    private static string Signature(IReadOnlyList<TrackedItem> items, ISet<string> unavailable) =>
        System.Text.Json.JsonSerializer.Serialize(new { items, unavailable });
}
