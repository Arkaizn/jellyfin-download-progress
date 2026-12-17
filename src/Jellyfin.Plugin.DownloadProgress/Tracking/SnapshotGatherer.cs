using System.Globalization;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Reads the services into a <see cref="ServiceSnapshot"/>. A <see cref="FullAsync"/> cycle reads Seerr, Radarr,
/// Sonarr, the clients and Jellyfin; a <see cref="ClientsAsync"/> cycle reads only the download clients (for the
/// 1 s live updates) and reuses the rest. A service that fails keeps its last good data and is marked unavailable.
/// </summary>
public sealed class SnapshotGatherer
{
    private const int PageSize = 100;
    private const int MaxPages = 20;
    private const int SabHistoryLimit = 40;

    /// <summary>
    /// Failed reads in a row before a download client counts as not reachable: they are read every second while
    /// someone watches, and one slow answer (SABnzbd while it unpacks) is no outage. Seerr, Radarr and Sonarr are
    /// read minutes apart, so one failure there already counts.
    /// </summary>
    public const int FailuresBeforeUnavailable = 3;

    // While every download is still in SABnzbd's queue its history has nothing new for the cards; read it now and then.
    private static readonly TimeSpan SabHistoryEvery = TimeSpan.FromSeconds(15);

    // A film without a digital or physical date is asked for again: those dates are announced late.
    private static readonly TimeSpan HomeDateRecheck = TimeSpan.FromHours(24);

    private readonly IServiceApi _api;
    private readonly IJellyfinIndex _index;
    private readonly TimeProvider _time;
    private readonly UnpackEstimator? _unpack;
    private readonly ILogger<SnapshotGatherer> _logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, TitleInfo> _titles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _titlesReadAt = new(StringComparer.Ordinal);
    private readonly HashSet<string> _unavailable = new(StringComparer.Ordinal);
    private readonly HashSet<string> _arrRead = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _failures = new(StringComparer.Ordinal);
    private readonly HashSet<string> _failedThisRead = new(StringComparer.Ordinal);
    private SabHistoryResponse? _sabHistory;
    private DateTimeOffset _sabHistoryAt;

    private List<SeerrRequest> _requests = [];
    private Dictionary<int, RadarrMovie> _movies = [];
    private Dictionary<int, SonarrSeries> _series = [];
    private Dictionary<int, IReadOnlyList<SonarrEpisode>> _episodes = [];
    private List<ArrQueueRecord> _radarrQueue = [];
    private List<ArrQueueRecord> _sonarrQueue = [];
    private Dictionary<string, DateTimeOffset> _radarrGrabs = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, string> _radarrFailures = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, string> _sonarrFailures = new Dictionary<string, string>();
    private Dictionary<string, DateTimeOffset> _sonarrGrabs = new(StringComparer.Ordinal);
    private DateTimeOffset? _radarrHistoryFrom;
    private DateTimeOffset? _sonarrHistoryFrom;
    private Dictionary<string, ClientDownload> _sabJobs = new(StringComparer.Ordinal);
    private Dictionary<string, ClientDownload> _qbitJobs = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, Guid> _inJellyfin = new Dictionary<string, Guid>();

    /// <summary>
    /// Initializes a new instance of the <see cref="SnapshotGatherer"/> class.
    /// </summary>
    /// <param name="api">Service API.</param>
    /// <param name="index">Jellyfin index.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="unpack">Unpack estimator that learns from SABnzbd's history (optional in tests).</param>
    public SnapshotGatherer(IServiceApi api, IJellyfinIndex index, TimeProvider time, ILogger<SnapshotGatherer> logger, UnpackEstimator? unpack = null)
    {
        _api = api;
        _index = index;
        _time = time;
        _logger = logger;
        _unpack = unpack;
    }

    /// <summary>Gets or sets the country (for example US) whose release dates a film takes from Seerr; without one, or without dates for it: US, then any.</summary>
    public string? Region { get; set; }

    /// <summary>Gets the services that failed in their last read.</summary>
    /// <returns>Service names.</returns>
    public IReadOnlySet<string> UnavailableServices()
    {
        lock (_lock)
        {
            return _unavailable.ToHashSet(StringComparer.Ordinal);
        }
    }

    /// <summary>Reads everything.</summary>
    /// <param name="memory">Items the plugin follows (their titles are read even without a live source).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The snapshot.</returns>
    public async Task<ServiceSnapshot> FullAsync(IReadOnlyCollection<ItemMemory> memory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(memory);
        lock (_lock)
        {
            _failedThisRead.Clear();
        }

        await ReadSeerrAsync(cancellationToken).ConfigureAwait(false);
        var wantedMovies = _requests.Where(r => r.Type == "movie" && r.Media?.TmdbId is not null).Select(r => r.Media!.TmdbId!.Value)
            .Concat(memory.Select(m => m.Last).Where(l => l is { IsMovie: true, TmdbId: not null }).Select(l => l!.TmdbId!.Value))
            .ToHashSet();
        var wantedSeries = _requests.Where(r => r.Type == "tv" && r.Media?.TvdbId is not null).Select(r => r.Media!.TvdbId!.Value)
            .Concat(memory.Select(m => m.Last).Where(l => l is { IsMovie: false, TvdbId: not null }).Select(l => l!.TvdbId!.Value))
            .ToHashSet();

        await ReadRadarrAsync(wantedMovies, cancellationToken).ConfigureAwait(false);
        await ReadSonarrAsync(wantedSeries, cancellationToken).ConfigureAwait(false);
        await ReadClientsAsync(cancellationToken).ConfigureAwait(false);
        await ReadTitlesAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            _inJellyfin = _index.Find(
                _movies.Values.Select(m => m.TmdbId).Concat(wantedMovies).ToHashSet(),
                _series.Values.Select(s => s.TvdbId).Concat(wantedSeries).ToHashSet());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Jellyfin library lookup failed");
        }

        return Compose();
    }

    /// <summary>Reads only the download clients, for the live progress.</summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The snapshot.</returns>
    public async Task<ServiceSnapshot> ClientsAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            _failedThisRead.Clear();
        }

        await ReadClientsAsync(cancellationToken).ConfigureAwait(false);
        return Compose();
    }

    // Grabs, and the items whose latest event is a failed download (a later grab or import means it moved on).
    private static (Dictionary<string, DateTimeOffset> Grabs, Dictionary<string, string> Failures) Events(IEnumerable<ArrHistoryRecord> history, Func<ArrHistoryRecord, string> key)
    {
        var grabs = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var last = new Dictionary<string, ArrHistoryRecord>(StringComparer.Ordinal);
        foreach (var h in history.Where(h => h.EventType is "grabbed" or "downloadFailed" or "downloadFolderImported").OrderBy(h => h.Date))
        {
            var k = key(h);
            if (h.EventType == "grabbed")
            {
                grabs[k] = h.Date; // in date order: the latest grab wins
            }

            last[k] = h;
        }

        var failures = last.Where(x => x.Value.EventType == "downloadFailed" && !string.IsNullOrEmpty(x.Value.DownloadId))
            .ToDictionary(x => x.Key, x => x.Value.DownloadId!.ToUpperInvariant(), StringComparer.Ordinal);
        return (grabs, failures);
    }

    // From the previous read with some overlap; at start, the last hour (a grab while Jellyfin restarted).
    private DateTimeOffset HistoryFrom(DateTimeOffset? last)
        => (last ?? _time.GetUtcNow() - TimeSpan.FromHours(1)) - TimeSpan.FromMinutes(2);

    private ServiceSnapshot Compose()
    {
        lock (_lock)
        {
            var jobs = new Dictionary<string, ClientDownload>(_sabJobs, StringComparer.Ordinal);
            foreach (var (k, v) in _qbitJobs)
            {
                jobs[k] = v;
            }

            return new ServiceSnapshot
            {
                Now = _time.GetUtcNow(),
                Requests = _requests,
                Movies = _movies,
                Series = _series,
                Episodes = _episodes,
                RadarrQueue = _radarrQueue,
                SonarrQueue = _sonarrQueue,
                RecentGrabs = _radarrGrabs.Concat(_sonarrGrabs).ToDictionary(StringComparer.Ordinal),
                RecentFailures = _radarrFailures.Concat(_sonarrFailures).ToDictionary(StringComparer.Ordinal),
                Jobs = jobs,
                InJellyfin = _inJellyfin,
                Titles = new Dictionary<string, TitleInfo>(_titles, StringComparer.Ordinal),
                Unavailable = _unavailable.ToHashSet(StringComparer.Ordinal),
                FailedReads = _failedThisRead.ToHashSet(StringComparer.Ordinal),
                ArrRead = _arrRead.ToHashSet(StringComparer.Ordinal),
            };
        }
    }

    private async Task ReadSeerrAsync(CancellationToken ct)
    {
        if (!_api.IsConfigured(ServiceKind.Seerr))
        {
            return;
        }

        await Guard(ServiceNames.Seerr, async () =>
        {
            var all = new List<SeerrRequest>();
            for (var page = 0; page < MaxPages; page++)
            {
                var result = await _api.GetAsync<SeerrRequestPage>(ServiceKind.Seerr, "/api/v1/request", Q(
                    ("take", PageSize.ToString(CultureInfo.InvariantCulture)),
                    ("skip", (page * PageSize).ToString(CultureInfo.InvariantCulture)),
                    ("filter", "unavailable"),
                    ("sort", "added")), ct).ConfigureAwait(false);
                all.AddRange(result.Results);
                if (result.Results.Count < PageSize)
                {
                    break;
                }
            }

            lock (_lock)
            {
                _requests = all;
            }
        }).ConfigureAwait(false);
    }

    private async Task ReadRadarrAsync(HashSet<int> wanted, CancellationToken ct)
    {
        if (!_api.IsConfigured(ServiceKind.Radarr))
        {
            return;
        }

        await Guard(ServiceNames.Radarr, async () =>
        {
            var queue = await _api.GetAsync<ArrQueuePage>(ServiceKind.Radarr, "/api/v3/queue", Q(
                ("pageSize", "500"), ("includeMovie", "true"), ("includeUnknownMovieItems", "false")), ct).ConfigureAwait(false);
            var movies = new Dictionary<int, RadarrMovie>();
            foreach (var r in queue.Records)
            {
                if (r.Movie is not null)
                {
                    movies[r.Movie.Id] = r.Movie;
                }
            }

            // Grabs since the last read: a download that finished before it ever showed in the queue.
            var from = HistoryFrom(_radarrHistoryFrom);
            var readAt = _time.GetUtcNow();
            var history = await _api.GetAsync<List<ArrHistoryRecord>>(ServiceKind.Radarr, "/api/v3/history/since", Q(
                ("date", from.UtcDateTime.ToString("o", CultureInfo.InvariantCulture)), ("includeMovie", "true")), ct).ConfigureAwait(false);
            var (grabs, failures) = Events(history.Where(h => h.Movie is not null), h => ItemKeys.Movie(h.Movie!.TmdbId));
            foreach (var h in history.Where(h => h.Movie is not null && h.EventType is "grabbed" or "downloadFailed"))
            {
                wanted.Add(h.Movie!.TmdbId); // the embedded movie is partial (no file state): fetch it in full like any followed title
            }

            foreach (var tmdb in wanted.Where(t => movies.Values.All(m => m.TmdbId != t)))
            {
                var found = await _api.GetAsync<List<RadarrMovie>>(ServiceKind.Radarr, "/api/v3/movie",
                    Q(("tmdbId", tmdb.ToString(CultureInfo.InvariantCulture))), ct).ConfigureAwait(false);
                foreach (var m in found)
                {
                    movies[m.Id] = m;
                }
            }

            lock (_lock)
            {
                _radarrQueue = queue.Records;
                _movies = movies;
                _radarrGrabs = grabs;
                _radarrFailures = failures;
                _radarrHistoryFrom = readAt;
                _arrRead.Add(ServiceNames.Radarr);
            }
        }).ConfigureAwait(false);
    }

    private async Task ReadSonarrAsync(HashSet<int> wanted, CancellationToken ct)
    {
        if (!_api.IsConfigured(ServiceKind.Sonarr))
        {
            return;
        }

        await Guard(ServiceNames.Sonarr, async () =>
        {
            var queue = await _api.GetAsync<ArrQueuePage>(ServiceKind.Sonarr, "/api/v3/queue", Q(
                ("pageSize", "1000"), ("includeSeries", "true"), ("includeEpisode", "true"), ("includeUnknownSeriesItems", "false")), ct).ConfigureAwait(false);
            var series = new Dictionary<int, SonarrSeries>();
            foreach (var r in queue.Records)
            {
                if (r.Series is not null)
                {
                    series[r.Series.Id] = r.Series;
                }
            }

            var from = HistoryFrom(_sonarrHistoryFrom);
            var readAt = _time.GetUtcNow();
            var history = await _api.GetAsync<List<ArrHistoryRecord>>(ServiceKind.Sonarr, "/api/v3/history/since", Q(
                ("date", from.UtcDateTime.ToString("o", CultureInfo.InvariantCulture)),
                ("includeSeries", "true"), ("includeEpisode", "true")), ct).ConfigureAwait(false);
            var withShow = history.Where(h => h.Series is not null && h.Episode is not null).ToList();
            var (grabs, failures) = Events(withShow, h => ItemKeys.Season(h.Series!.TvdbId, h.Episode!.SeasonNumber));
            foreach (var h in withShow.Where(h => h.EventType is "grabbed" or "downloadFailed"))
            {
                wanted.Add(h.Series!.TvdbId);
            }

            foreach (var tvdb in wanted.Where(t => series.Values.All(s => s.TvdbId != t)))
            {
                var found = await _api.GetAsync<List<SonarrSeries>>(ServiceKind.Sonarr, "/api/v3/series",
                    Q(("tvdbId", tvdb.ToString(CultureInfo.InvariantCulture))), ct).ConfigureAwait(false);
                foreach (var s in found)
                {
                    series[s.Id] = s;
                }
            }

            var episodes = new Dictionary<int, IReadOnlyList<SonarrEpisode>>();
            foreach (var id in series.Keys)
            {
                episodes[id] = await _api.GetAsync<List<SonarrEpisode>>(ServiceKind.Sonarr, "/api/v3/episode",
                    Q(("seriesId", id.ToString(CultureInfo.InvariantCulture))), ct).ConfigureAwait(false);
            }

            lock (_lock)
            {
                _sonarrQueue = queue.Records;
                _series = series;
                _episodes = episodes;
                _sonarrGrabs = grabs;
                _sonarrFailures = failures;
                _sonarrHistoryFrom = readAt;
                _arrRead.Add(ServiceNames.Sonarr);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Whether SABnzbd's history is needed now: a tracked Usenet download is not in its queue (verifying, unpacking
    /// or done: those steps are only in the history), or the last history read is older than 15 s.
    /// </summary>
    /// <param name="records">Radarr/Sonarr queue records.</param>
    /// <param name="queue">SABnzbd's queue just read.</param>
    /// <param name="lastRead">When the history was last read.</param>
    /// <param name="now">Now.</param>
    /// <returns>True to read the history.</returns>
    public static bool NeedsSabHistory(IEnumerable<ArrQueueRecord> records, SabQueueResponse queue, DateTimeOffset lastRead, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(records);
        ArgumentNullException.ThrowIfNull(queue);
        if (now - lastRead >= SabHistoryEvery)
        {
            return true;
        }

        var inQueue = queue.Queue.Slots.Select(s => s.NzoId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return records.Any(r => r.Protocol == "usenet" && !string.IsNullOrEmpty(r.DownloadId) && !inQueue.Contains(r.DownloadId));
    }

    private async Task ReadClientsAsync(CancellationToken ct)
    {
        List<ArrQueueRecord> records;
        lock (_lock)
        {
            records = [.. _radarrQueue, .. _sonarrQueue];
        }

        if (records.Any(r => r.Protocol == "usenet") && _api.IsConfigured(ServiceKind.Sabnzbd))
        {
            await Guard(ServiceNames.Sabnzbd, async () =>
            {
                var queue = await _api.GetAsync<SabQueueResponse>(ServiceKind.Sabnzbd, "/api", Q(("mode", "queue")), ct).ConfigureAwait(false);
                var history = _sabHistory;
                if (history is null || NeedsSabHistory(records, queue, _sabHistoryAt, _time.GetUtcNow()))
                {
                    history = await _api.GetAsync<SabHistoryResponse>(ServiceKind.Sabnzbd, "/api",
                        Q(("mode", "history"), ("limit", SabHistoryLimit.ToString(CultureInfo.InvariantCulture))), ct).ConfigureAwait(false);
                    _sabHistory = history;
                    _sabHistoryAt = _time.GetUtcNow();
                    _unpack?.Learn(history.History.Slots);
                }

                var jobs = ClientDownloadMapper.FromSabnzbd(queue, history);
                lock (_lock)
                {
                    _sabJobs = jobs;
                }
            }).ConfigureAwait(false);
        }
        else
        {
            lock (_lock)
            {
                _sabJobs = new Dictionary<string, ClientDownload>(StringComparer.Ordinal);
            }
        }

        var hashes = records.Where(r => r.Protocol == "torrent" && !string.IsNullOrEmpty(r.DownloadId))
            .Select(r => r.DownloadId!.ToLowerInvariant()).Distinct().ToList();
        if (hashes.Count > 0 && _api.IsConfigured(ServiceKind.QBittorrent))
        {
            await Guard(ServiceNames.QBittorrent, async () =>
            {
                var torrents = await _api.GetAsync<List<QbitTorrent>>(ServiceKind.QBittorrent, "/api/v2/torrents/info",
                    Q(("hashes", string.Join('|', hashes))), ct).ConfigureAwait(false);
                var jobs = ClientDownloadMapper.FromQbittorrent(torrents);
                lock (_lock)
                {
                    _qbitJobs = jobs;
                }
            }).ConfigureAwait(false);
        }
        else
        {
            lock (_lock)
            {
                _qbitJobs = new Dictionary<string, ClientDownload>(StringComparer.Ordinal);
            }
        }
    }

    private async Task ReadTitlesAsync(CancellationToken ct)
    {
        var wanted = new List<(string Key, bool Movie, int TmdbId)>();
        lock (_lock)
        {
            foreach (var r in _requests)
            {
                if (r.Type == "movie" && r.Media?.TmdbId is int m)
                {
                    wanted.Add((ItemKeys.Movie(m), true, m));
                }
                else if (r.Type == "tv" && r.Media is { TvdbId: int tv, TmdbId: int tmdb })
                {
                    wanted.Add((ItemKeys.Series(tv), false, tmdb));
                }
            }

            foreach (var m in _movies.Values)
            {
                wanted.Add((ItemKeys.Movie(m.TmdbId), true, m.TmdbId));
            }

            foreach (var s in _series.Values.Where(s => s.TmdbId is not null))
            {
                wanted.Add((ItemKeys.Series(s.TvdbId), false, s.TmdbId!.Value));
            }

            var now = _time.GetUtcNow();
            wanted.RemoveAll(w => _titles.TryGetValue(w.Key, out var known) && !(w.Movie && HomeDateMissing(known, w.TmdbId, w.Key, now)));
        }

        if (wanted.Count == 0 || !_api.IsConfigured(ServiceKind.Seerr))
        {
            return;
        }

        foreach (var (key, movie, tmdb) in wanted.DistinctBy(w => w.Key))
        {
            try
            {
                TitleInfo info;
                if (movie)
                {
                    var d = await _api.GetAsync<SeerrMovieDetails>(ServiceKind.Seerr, "/api/v1/movie/" + tmdb.ToString(CultureInfo.InvariantCulture), null, ct).ConfigureAwait(false);
                    info = new TitleInfo(d.Title ?? string.Empty, Year(d.ReleaseDate), d.PosterPath, ReleaseOf(d, SeerrReleaseDate.Theatrical, Region) ?? Date(d.ReleaseDate), d.Overview,
                        ReleaseOf(d, SeerrReleaseDate.Digital, Region), ReleaseOf(d, SeerrReleaseDate.Physical, Region));
                }
                else
                {
                    var d = await _api.GetAsync<SeerrTvDetails>(ServiceKind.Seerr, "/api/v1/tv/" + tmdb.ToString(CultureInfo.InvariantCulture), null, ct).ConfigureAwait(false);
                    info = new TitleInfo(d.Name ?? string.Empty, Year(d.FirstAirDate), d.PosterPath, null, d.Overview);
                }

                lock (_lock)
                {
                    _titles[key] = info;
                    _titlesReadAt[key] = _time.GetUtcNow();
                }
            }
            catch (ServiceException)
            {
                // Titles are cosmetic; the arr app's title is used meanwhile (or the last answer). Seerr not answering: try next time.
                break;
            }
        }
    }

    /// <summary>The earliest date of one kind for a film: in the country, else in the US, else anywhere.</summary>
    /// <param name="details">Seerr's film details.</param>
    /// <param name="type">TMDB release type.</param>
    /// <param name="region">Country code, or none.</param>
    /// <returns>The date, or null when Seerr lists none of this kind.</returns>
    internal static DateTimeOffset? ReleaseOf(SeerrMovieDetails details, int type, string? region)
    {
        var countries = details.Releases?.Results ?? [];
        DateTimeOffset? In(Func<SeerrCountryReleases, bool> which) => countries.Where(which)
            .SelectMany(c => c.ReleaseDates).Where(r => r.Type == type).Select(r => Date(r.ReleaseDate)).Min();
        return (string.IsNullOrEmpty(region) ? null : In(c => string.Equals(c.Country, region, StringComparison.OrdinalIgnoreCase)))
            ?? In(c => string.Equals(c.Country, "US", StringComparison.OrdinalIgnoreCase))
            ?? In(_ => true);
    }

    // Called under the lock. Not asked again while Radarr already knows a home date or has the file.
    private bool HomeDateMissing(TitleInfo known, int tmdb, string key, DateTimeOffset now) =>
        known.Digital is null && known.Physical is null
        && (!_titlesReadAt.TryGetValue(key, out var readAt) || now - readAt >= HomeDateRecheck)
        && !_movies.Values.Any(m => m.TmdbId == tmdb && (m.HasFile || m.DigitalRelease is not null || m.PhysicalRelease is not null));

    private async Task Guard(string service, Func<Task> read)
    {
        try
        {
            await read().ConfigureAwait(false);
            lock (_lock)
            {
                _failures.Remove(service);
                if (_unavailable.Remove(service))
                {
                    _logger.LogInformation("{Service} answers again", service);
                }
            }
        }
        catch (ServiceException ex)
        {
            lock (_lock)
            {
                // The last answer's data stays in use until the service has failed several reads in a row.
                _failedThisRead.Add(service);
                var failed = _failures[service] = _failures.GetValueOrDefault(service) + 1;
                var client = service is ServiceNames.Sabnzbd or ServiceNames.QBittorrent;
                if (client && failed < FailuresBeforeUnavailable)
                {
                    _logger.LogDebug("{Service} did not answer ({Failed} in a row): {Reason}", service, failed, ex.Reason);
                }
                else if (_unavailable.Add(service))
                {
                    _logger.LogWarning("{Service} unavailable after {Failed} failed reads: {Reason}", service, failed, ex.Reason);
                }
            }
        }
    }

    private static List<KeyValuePair<string, string>> Q(params (string Key, string Value)[] pairs) =>
        pairs.Select(p => new KeyValuePair<string, string>(p.Key, p.Value)).ToList();

    private static int? Year(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : null;

    private static DateTimeOffset? Date(string? date) =>
        DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
