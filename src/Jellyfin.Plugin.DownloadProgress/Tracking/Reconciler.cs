using System.Globalization;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Tuning for <see cref="Reconciler"/>.</summary>
public sealed class ReconcileOptions
{
    /// <summary>Gets or sets how long Ready cards stay.</summary>
    public TimeSpan ReadyRetention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Gets or sets how long a failed download keeps its "download failed" note on a card that searches again.</summary>
    public TimeSpan NoReleaseAfter { get; set; } = TimeSpan.FromHours(24);

    /// <summary>Gets or sets after how long searching without a release a released title moves to the Not found tab.</summary>
    public TimeSpan NotFoundAfter { get; set; } = TimeSpan.FromDays(30);

    /// <summary>Gets or sets how long after the import Jellyfin may take before admins are told.</summary>
    public TimeSpan JellyfinTimeout { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets how long an approved title may be missing from Radarr/Sonarr before the card says so (Seerr sends it right after approval).</summary>
    public TimeSpan ArrMissingAfter { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>Gets or sets items removed lately, kept by the caller between reconciles: when, and the latest grab
    /// they knew. The arr history still lists that grab for a while and must not bring them back; a newer grab
    /// does, even in the same second.</summary>
    public IDictionary<string, RemovedItem> RecentlyRemoved { get; set; } = new Dictionary<string, RemovedItem>();

    /// <summary>Gets or sets the unpack estimate: size and time spent so far → time left, or null without history.</summary>
    public Func<long, TimeSpan, TimeSpan?>? UnpackEstimate { get; set; }

    /// <summary>Gets or sets after how long without new bytes a running download shows "No progress".</summary>
    public TimeSpan NoProgressAfter { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Gets or sets the bytes left per downloading item and since when they have not changed, kept by the
    /// caller between reconciles (not saved: the bytes change every second; after a restart the wait starts again).</summary>
    public IDictionary<string, BytesSeen> ProgressSeen { get; set; } = new Dictionary<string, BytesSeen>();

    /// <summary>Gets or sets how many days after its cinema date a film without a digital or physical date is expected (null: no estimate).</summary>
    public int? EstimateAfterDays { get; set; }
}

/// <summary>Result of one reconcile.</summary>
/// <param name="Items">Cards to show.</param>
/// <param name="Removed">Memories of items that are gone (declined, deleted, retention over): their placeholders go.</param>
public sealed record ReconcileResult(IReadOnlyList<TrackedItem> Items, IReadOnlyList<ItemMemory> Removed)
{
    /// <summary>Gets the alerts this reconcile causes (planned once, flags saved with the memory).</summary>
    public IReadOnlyList<Notifications.Alert> Alerts { get; init; } = [];
}

/// <summary>
/// Builds the cards from one <see cref="ServiceSnapshot"/> and the plugin's memory. Pure: no I/O, the clock
/// is <see cref="ServiceSnapshot.Now"/>. The memory dictionary is updated in place (new items, step times,
/// failures, ready times) and is what gets persisted.
/// </summary>
public static class Reconciler
{
    private static readonly TimeSpan RemovedGrace = TimeSpan.FromMinutes(10);

    // Radarr's own rule: a film without a digital or physical date counts as released 90 days after its cinema date.
    private static readonly TimeSpan CinemaOnlyWait = TimeSpan.FromDays(90);

    /// <summary>Runs one reconcile.</summary>
    /// <param name="s">Snapshot.</param>
    /// <param name="memory">Memory by key, updated in place.</param>
    /// <param name="options">Options.</param>
    /// <returns>The cards and the removed memories.</returns>
    public static ReconcileResult Build(ServiceSnapshot s, IDictionary<string, ItemMemory> memory, ReconcileOptions options)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(options);

        var drafts = new Dictionary<string, Draft>(StringComparer.Ordinal);
        Draft Get(string key, bool isMovie, int? tmdb, int? tvdb, int? season)
        {
            if (!drafts.TryGetValue(key, out var d))
            {
                d = new Draft(key, isMovie, tmdb, tvdb, season);
                drafts[key] = d;
            }

            return d;
        }

        foreach (var r in s.Requests)
        {
            if (r.Is4k || r.Media is null || r.Status is not (SeerrRequestStatus.Pending or SeerrRequestStatus.Approved or SeerrRequestStatus.Completed))
            {
                continue;
            }

            if (r.Type == "movie" && r.Media.TmdbId is int tmdb)
            {
                Get(ItemKeys.Movie(tmdb), true, tmdb, null, null).Requests.Add(r);
            }
            else if (r.Type == "tv" && r.Media.TvdbId is int tvdb)
            {
                foreach (var season in r.Seasons.Where(x => x.SeasonNumber > 0))
                {
                    Get(ItemKeys.Season(tvdb, season.SeasonNumber), false, r.Media.TmdbId, tvdb, season.SeasonNumber).Requests.Add(r);
                }
            }
        }

        foreach (var rec in s.RadarrQueue)
        {
            if (rec.MovieId is int id && s.Movies.TryGetValue(id, out var movie))
            {
                Get(ItemKeys.Movie(movie.TmdbId), true, movie.TmdbId, null, null).Records.Add(rec);
            }
        }

        foreach (var rec in s.SonarrQueue)
        {
            if (rec.SeriesId is int id && rec.SeasonNumber is int season && s.Series.TryGetValue(id, out var series))
            {
                Get(ItemKeys.Season(series.TvdbId, season), false, series.TmdbId, series.TvdbId, season).Records.Add(rec);
            }
        }

        foreach (var gone in options.RecentlyRemoved.Where(x => s.Now - x.Value.RemovedAt > RemovedGrace).Select(x => x.Key).ToList())
        {
            options.RecentlyRemoved.Remove(gone);
        }

        foreach (var (key, grabbedAt) in s.RecentGrabs)
        {
            if (drafts.TryGetValue(key, out var grabbed))
            {
                grabbed.RecentlyGrabbed = true;
                continue;
            }

            // A followed item keeps its card through the gap between leaving the queue and the import (a fast
            // download is in neither for a moment). A removed one comes back only for a grab newer than it knew.
            if (!memory.ContainsKey(key) && options.RecentlyRemoved.TryGetValue(key, out var tomb) && grabbedAt <= tomb.LastGrab)
            {
                continue;
            }

            if (ItemKeys.TryParseMovie(key, out var tmdb) && s.Movies.Values.Any(m => m.TmdbId == tmdb))
            {
                Get(key, true, tmdb, null, null).RecentlyGrabbed = true;
            }
            else if (ItemKeys.TryParseSeason(key, out var tvdb, out var season) && s.Series.Values.FirstOrDefault(x => x.TvdbId == tvdb) is { } show)
            {
                Get(key, false, show.TmdbId, tvdb, season).RecentlyGrabbed = true;
            }
        }

        // Items the plugin followed that lost their live source (request now "available", queue done):
        // they continue from memory until they are Ready and the retention is over.
        foreach (var m in memory.Values)
        {
            if (!drafts.ContainsKey(m.Key) && m.Last is { } last)
            {
                Get(m.Key, last.IsMovie, last.TmdbId, last.TvdbId, last.SeasonNumber).FromMemoryOnly = true;
            }
        }

        var items = new List<TrackedItem>();
        var removed = new List<ItemMemory>();
        foreach (var d in drafts.Values)
        {
            memory.TryGetValue(d.Key, out var mem);
            var item = d.IsMovie ? BuildMovie(d, s, mem, options) : BuildSeason(d, s, mem, options);
            if (item is null)
            {
                if (mem is not null)
                {
                    memory.Remove(d.Key);
                    removed.Add(mem);
                    options.RecentlyRemoved[d.Key] = new RemovedItem(s.Now, s.RecentGrabs.TryGetValue(d.Key, out var last) ? last : s.Now);
                }

                continue;
            }

            if (mem is null)
            {
                // First sight of something already finished: old content, not a download to follow.
                if (d.Records.Count == 0 && !d.RecentlyGrabbed && item.Step >= Step.WaitingForJellyfin)
                {
                    continue;
                }

                mem = new ItemMemory { Key = d.Key, FirstSeen = s.Now, AlreadyInLibrary = item.AlreadyInLibrary, AlertsInitialized = true };
                memory[d.Key] = mem;
                item = d.IsMovie ? BuildMovie(d, s, mem, options)! : BuildSeason(d, s, mem, options)!;
            }

            if (d.Records.Count == 0 && s.RecentFailures.TryGetValue(d.Key, out var failedId) && mem.FailuresSeen.Add(failedId))
            {
                // failed and already removed by Radarr/Sonarr before a read saw it: the history says so
                mem.FailedAt ??= s.Now;
                item = (d.IsMovie ? BuildMovie(d, s, mem, options) : BuildSeason(d, s, mem, options)) ?? item;
            }

            Remember(item, d, mem, s.Now);
            Progressing(item, options, s.Now);
            if (item.Step is Step.Verifying or Step.Repairing or Step.Unpacking)
            {
                // a client's download time means nothing here; unpacking gets an estimate only with history
                item.Eta = item.Step == Step.Unpacking && options.UnpackEstimate is { } estimate && mem.StepTimes.TryGetValue(Step.Unpacking, out var since)
                    ? estimate(item.TotalBytes, s.Now - since)
                    : null;
            }
            if (item.Step == Step.Ready && mem.ReadyAt + options.ReadyRetention < s.Now)
            {
                memory.Remove(d.Key);
                removed.Add(mem);
                continue;
            }

            items.Add(item);
        }

        foreach (var stale in options.ProgressSeen.Keys.Where(k => !items.Any(i => i.Key == k && i.Step == Step.Downloading)).ToList())
        {
            options.ProgressSeen.Remove(stale);
        }

        items.Sort(static (a, b) => a.FirstSeen.CompareTo(b.FirstSeen));
        return new ReconcileResult(items, removed);
    }

    private static TrackedItem? BuildMovie(Draft d, ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o)
    {
        var tmdb = d.TmdbId!.Value;
        var movie = s.Movies.Values.FirstOrDefault(m => m.TmdbId == tmdb);
        var pending = d.Requests.Count > 0 && d.Requests.All(r => r.Status == SeerrRequestStatus.Pending);
        var recentFailure = mem?.FailedAt is { } failed && s.Now - failed < o.NoReleaseAfter && movie is not null;
        if (d.FromMemoryOnly && (movie is null || (!movie.HasFile && mem?.ReadyAt is null)) && !recentFailure)
        {
            return null; // request removed or declined, or title deleted (also after it was ready)
        }

        if (movie is null && d.Requests.Count == 0 && d.Records.Count == 0 && mem?.ReadyAt is null)
        {
            return null;
        }

        var item = NewItem(d, s, mem, ItemKeys.Movie(tmdb));
        if (movie is not null)
        {
            item.Title = movie.Title;
            item.Year = movie.Year > 0 ? movie.Year : item.Year;
            item.ImdbId = movie.ImdbId;
            item.ArrId = movie.Id;
            item.ArrSlug = movie.TitleSlug;
            item.RootFolder = RootOf(movie.RootFolderPath, movie.Path);
            item.ArrPath = movie.Path;
            item.QualityProfileId = movie.QualityProfileId;
        }

        var title = s.Titles.GetValueOrDefault(item.Key);
        HomeRelease(item, movie, title, s.Now, o);

        item.AlreadyInLibrary = mem?.AlreadyInLibrary
            ?? ((movie?.HasFile == true || s.InJellyfin.ContainsKey(item.Key)) && d.Records.Count > 0);

        if (d.Records.Count > 0)
        {
            var best = d.Records.Select(r => FromDownload([r], s)).OrderByDescending(x => x.Step).First();
            Apply(item, best);
            item.Downloads = Refs(d.Records, s);
            if (mem?.WaitingUntil is not null)
            {
                mem.WaitingUntil = null; // a release turned up early: back to the normal tabs
            }
        }
        else if (movie?.HasFile == true && (mem is null || !mem.AlreadyInLibrary || mem.StepTimes.ContainsKey(Step.Grabbed)))
        {
            Imported(item, s, mem, o, s.InJellyfin.TryGetValue(item.Key, out var id) ? id : null);
        }
        else if (pending)
        {
            item.Step = Step.PendingApproval;
        }
        else if (mem?.WaitingUntil is { } until && until > s.Now)
        {
            item.Step = Step.WaitingForRelease;
            item.RetryAt = until;
        }
        else if (movie is not null && (!movie.IsAvailable || (CinemaOnlyUntil(movie, title) > s.Now && !ShowsItsState(movie, s, mem, o))))
        {
            item.Step = Step.WaitingForRelease;
        }
        else
        {
            // a film held back as "cinema only" starts its search when that wait ends, not on its cinema day
            Searching(item, mem, o, s.Now, movie?.Added is null ? null : Later(movie.Added, CinemaOnlyUntil(movie, title) ?? ReleasedAt(movie, s.Now)));
            if (movie is null)
            {
                NotSearched(item, s, mem, o, ServiceNames.Radarr, AttentionReason.NotInArr, "Radarr does not have this film, so nothing searches for it. It was probably removed there: send the request again from Seerr or add the film in Radarr.");
                StillApproved(item);
            }
            else if (!movie.Monitored)
            {
                NotSearched(item, s, mem, o, ServiceNames.Radarr, AttentionReason.NotMonitored, "Radarr does not monitor this film, so it never searches for it. Turn monitoring on in Radarr.");
            }
            else if (movie.LastSearchTime is null)
            {
                NotSearched(item, s, mem, o, ServiceNames.Radarr, AttentionReason.Missing, "Radarr has this film and monitors it, but never searched for it. Start a search.");
            }
        }

        Unavailable(item, s, movie is null && d.Records.Count == 0 ? null : ServiceNames.Radarr);
        return item;
    }

    private static TrackedItem? BuildSeason(Draft d, ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o)
    {
        var tvdb = d.TvdbId!.Value;
        var seasonNo = d.Season!.Value;
        var series = s.Series.Values.FirstOrDefault(x => x.TvdbId == tvdb);
        var pending = d.Requests.Count > 0 && d.Requests.All(r => r.Status == SeerrRequestStatus.Pending);
        var all = series is not null && s.Episodes.TryGetValue(series.Id, out var eps)
            ? eps.Where(e => e.SeasonNumber == seasonNo && e.EpisodeNumber > 0).OrderBy(e => e.EpisodeNumber).ToList()
            : [];

        // Which episodes this card is about: the whole season when requested, else those seen in the queue.
        var queued = d.Records.Where(r => r.EpisodeId is not null).Select(r => r.EpisodeId!.Value).ToHashSet();
        var followed = new HashSet<int>(mem?.Episodes ?? []);
        foreach (var e in all.Where(e => queued.Contains(e.Id)))
        {
            followed.Add(e.EpisodeNumber);
        }

        var requested = d.Requests.Count > 0 || (mem?.Last is { ArrOnly: false });
        var episodes = requested ? all : all.Where(e => followed.Contains(e.EpisodeNumber)).ToList();
        if (series is null && d.Requests.Count == 0)
        {
            return null;
        }

        if (d.FromMemoryOnly && mem?.ReadyAt is null && !episodes.Any(e => e.HasFile))
        {
            return null;
        }

        if (d.FromMemoryOnly && d.Records.Count == 0 && mem?.ReadyAt is null && series is not null
            && (!series.Monitored || series.Seasons.Any(x => x.SeasonNumber == seasonNo && !x.Monitored)))
        {
            return null; // no request any more and nothing searches for it (for example after "Remove request")
        }

        // Seerr counts seasons by TMDB, Sonarr by TVDB, and they do not always agree: a requested season Sonarr does
        // not have at all (with nothing for it in the queue) is not a season of this show there, so it gets no card.
        if (series is not null && s.ArrRead.Contains(ServiceNames.Sonarr) && !s.Unavailable.Contains(ServiceNames.Sonarr)
            && series.Seasons.Count > 0 && series.Seasons.All(x => x.SeasonNumber != seasonNo)
            && d.Records.Count == 0 && episodes.Count == 0)
        {
            return null;
        }

        var item = NewItem(d, s, mem, ItemKeys.Series(tvdb));
        item.SeasonNumber = seasonNo;
        if (series is not null)
        {
            item.Title = series.Title;
            item.Year = series.Year > 0 ? series.Year : item.Year;
            item.ImdbId = series.ImdbId;
            item.ArrId = series.Id;
            item.ArrSlug = series.TitleSlug;
            item.RootFolder = RootOf(series.RootFolderPath, series.Path);
            item.ArrPath = series.Path;
            item.QualityProfileId = series.QualityProfileId;
            item.IsAnime = string.Equals(series.SeriesType, "anime", StringComparison.OrdinalIgnoreCase);
        }

        item.AlreadyInLibrary = mem?.AlreadyInLibrary
            ?? (s.InJellyfin.ContainsKey(ItemKeys.Series(tvdb))
                || (all.Any(e => e.HasFile) && d.Records.Count > 0)
                || (series is not null && s.Episodes.TryGetValue(series.Id, out var every) && every.Any(e => e.SeasonNumber != seasonNo && e.HasFile)));

        var states = new List<EpisodeState>();
        var downloads = new List<Snapshot>();
        foreach (var e in episodes)
        {
            var recs = d.Records.Where(r => r.EpisodeId == e.Id).ToList();
            Step step;
            double progress = 0;
            if (recs.Count > 0)
            {
                var snap = FromDownload(recs, s);
                downloads.Add(snap);
                step = snap.Step;
                progress = snap.Progress;
            }
            else if (e.HasFile)
            {
                step = s.InJellyfin.ContainsKey(ItemKeys.Episode(tvdb, seasonNo, e.EpisodeNumber)) ? Step.Ready : Step.WaitingForJellyfin;
                progress = 1;
            }
            else if (e.AirDateUtc is null || e.AirDateUtc > s.Now || (mem?.WaitingUntil is { } u && u > s.Now))
            {
                step = Step.WaitingForRelease;
            }
            else
            {
                step = pending ? Step.PendingApproval : Step.Searching;
            }

            states.Add(new EpisodeState(e.EpisodeNumber, e.Title, step, progress, e.AirDateUtc));
        }

        if (series is null)
        {
            item.Step = pending ? Step.PendingApproval : Step.Searching; // Seerr has not sent it to Sonarr yet
            if (!pending)
            {
                NotSearched(item, s, mem, o, ServiceNames.Sonarr, AttentionReason.NotInArr, "Sonarr does not have this show, so nothing searches for it. It was probably removed there: send the request again from Seerr or add the show in Sonarr.");
                StillApproved(item);
            }

            Unavailable(item, s, null);
            return item;
        }

        item.Episodes = states;
        if (downloads.Count > 0 && mem?.WaitingUntil is not null)
        {
            mem.WaitingUntil = null;
        }

        // Imported episodes Jellyfin has not shown yet still count as work in progress for the headline.
        var active = states.Where(x => x.Step is >= Step.Grabbed and <= Step.WaitingForJellyfin).ToList();
        var unique = downloads.GroupBy(x => x.DownloadId).Select(g => g.First()).ToList();
        if (active.Count > 0 && unique.Count == 0)
        {
            Imported(item, s, mem, o, null); // waiting for Jellyfin, with the "not in Jellyfin" alert after a while
        }
        else if (active.Count > 0)
        {
            // The step most active episodes are in; on a tie the one furthest behind.
            item.Step = active.GroupBy(x => x.Step).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
            item.TotalBytes = unique.Sum(x => x.TotalBytes);
            item.LeftBytes = unique.Sum(x => x.LeftBytes);
            item.Progress = item.TotalBytes > 0 ? 1 - ((double)item.LeftBytes / item.TotalBytes) : unique.Average(x => x.Progress);
            item.Eta = unique.Max(x => x.Eta);
            item.SlowUpdates = unique.Any(x => x.Slow);
            item.Stalled = unique.All(x => x.Stalled);
            var problem = unique.FirstOrDefault(x => x.Attention != AttentionReason.None);
            if (problem is not null)
            {
                item.Attention = problem.Attention;
                item.AttentionDetail = problem.Detail;
            }

            item.Downloads = Refs(d.Records, s);
        }
        else if (states.Count > 0 && states.All(x => x.Step == Step.PendingApproval || x.Step >= Step.WaitingForJellyfin) && states.Any(x => x.Step == Step.PendingApproval))
        {
            item.Step = Step.PendingApproval;
        }
        else if (states.Any(x => x.Step is Step.Searching or Step.PendingApproval))
        {
            item.Step = pending ? Step.PendingApproval : Step.Searching;
            if (!pending)
            {
                var firstAired = states.Where(x => x.Step == Step.Searching).Min(x => x.AirDate);
                Searching(item, mem, o, s.Now, series.Added is null ? null : Later(series.Added, firstAired));
                var season = series.Seasons.FirstOrDefault(x => x.SeasonNumber == seasonNo);
                var searching = states.Where(x => x.Step == Step.Searching).Select(x => x.EpisodeNumber).ToHashSet();
                if (!series.Monitored || season is { Monitored: false })
                {
                    NotSearched(item, s, mem, o, ServiceNames.Sonarr, AttentionReason.NotMonitored, $"Sonarr does not monitor season {seasonNo} of this show, so it never searches for it. Turn monitoring on in Sonarr.");
                }
                else if (searching.Count > 0 && episodes.Where(e => searching.Contains(e.EpisodeNumber)).All(e => e.LastSearchTime is null))
                {
                    NotSearched(item, s, mem, o, ServiceNames.Sonarr, AttentionReason.Missing, $"Sonarr has season {seasonNo} of this show and monitors it, but never searched for its missing episodes. Start a search.");
                }
            }
        }
        else if (states.Any(x => x.Step == Step.WaitingForRelease))
        {
            item.Step = Step.WaitingForRelease;
            item.RetryAt = mem?.WaitingUntil is { } until && until > s.Now ? until : null;
            item.ExpectedRelease = states.Where(x => x.Step == Step.WaitingForRelease && x.AirDate > s.Now).Min(x => x.AirDate);
        }
        else if (states.Count > 0)
        {
            var allIn = states.All(x => x.Step == Step.Ready);
            Imported(item, s, mem, o, allIn ? (s.InJellyfin.TryGetValue(item.Key, out var sid) ? sid : Guid.Empty) : null);
        }
        else
        {
            item.Step = pending ? Step.PendingApproval : Step.Searching;
        }

        if (item.Attention == AttentionReason.None && mem?.FailedAt is not null && item.Step < Step.Grabbed && item.Step != Step.WaitingForRelease)
        {
            item.Attention = AttentionReason.DownloadFailed;
            item.AttentionDetail = mem.FailureDetail;
        }

        Unavailable(item, s, ServiceNames.Sonarr);
        return item;
    }

    private static TrackedItem NewItem(Draft d, ServiceSnapshot s, ItemMemory? mem, string titleKey)
    {
        var item = new TrackedItem
        {
            Key = d.Key,
            IsMovie = d.IsMovie,
            TmdbId = d.TmdbId ?? d.Requests.Select(r => r.Media?.TmdbId).FirstOrDefault(x => x is not null) ?? mem?.Last?.TmdbId,
            TvdbId = d.TvdbId,
            SeasonNumber = d.Season,
            ArrOnly = d.Requests.Count == 0 && (mem?.Last?.ArrOnly ?? true),
            FirstSeen = mem?.FirstSeen ?? s.Now,
            ReadyAt = mem?.ReadyAt,
            JellyfinItemId = mem?.JellyfinItemId,
            Title = mem?.Last?.Title ?? string.Empty,
            Year = mem?.Last?.Year,
            PosterPath = mem?.Last?.PosterPath,
        };

        if (s.Titles.TryGetValue(titleKey, out var t))
        {
            item.Title = t.Title;
            item.Year = t.Year ?? item.Year;
            item.PosterPath = t.PosterPath ?? item.PosterPath;
            item.Overview = t.Overview;
        }

        var bars = new List<Guid>(mem?.PlaceholderItemIds ?? []);
        if (s.InJellyfin.TryGetValue(titleKey, out var real) && real != Guid.Empty)
        {
            bars.Add(real);
            item.LibraryItemId = real;
        }

        item.BarItemIds = bars.Distinct().ToList();
        item.SeerrRequestIds = d.Requests.Select(r => r.Id).Distinct().Order().ToList();
        var requesters = d.Requests
            .Where(r => r.RequestedBy is not null)
            .Select(r => new Requester(ParseUserId(r.RequestedBy!.JellyfinUserId), r.RequestedBy.DisplayName))
            .Distinct()
            .ToList();
        item.Requesters = requesters.Count > 0 ? requesters : mem?.Last?.Requesters ?? [];
        if (d.Requests.Count == 0 && mem?.Last is { ArrOnly: false } last)
        {
            item.ArrOnly = false;
            item.SeerrRequestIds = last.SeerrRequestIds;
        }

        return item;
    }

    private static void Imported(TrackedItem item, ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o, Guid? jellyfinId)
    {
        var importedAt = mem?.ImportedAt ?? s.Now;
        if (mem is not null)
        {
            mem.ImportedAt ??= s.Now;
        }

        if (jellyfinId is not null || mem?.JellyfinItemId is not null)
        {
            item.Step = Step.Ready;
            item.JellyfinItemId = jellyfinId is { } g && g != Guid.Empty ? g : mem?.JellyfinItemId;
            item.Progress = 1;
            return;
        }

        item.Step = Step.WaitingForJellyfin;
        item.Progress = 1;
        if (s.Now - importedAt > o.JellyfinTimeout)
        {
            item.Attention = AttentionReason.NotInJellyfin;
        }
    }

    /// <summary>
    /// A released title Radarr/Sonarr search for. Searching started when the app added it or when it came out,
    /// whichever is later (without the app's "added" date: when the plugin first saw it searching); after <see cref="ReconcileOptions.NotFoundAfter"/>
    /// the card moves to the Not found tab.
    /// </summary>
    private static void Searching(TrackedItem item, ItemMemory? mem, ReconcileOptions o, DateTimeOffset now, DateTimeOffset? arrSince)
    {
        item.Step = Step.Searching;
        item.SearchingSince = arrSince is { } a && a <= now
            ? a
            : mem is not null && mem.StepTimes.TryGetValue(Step.Searching, out var own) ? own : now;
        if (mem?.FailedAt is not null)
        {
            item.Attention = AttentionReason.DownloadFailed;
            item.AttentionDetail = mem.FailureDetail;
        }
        else if (item.SearchingSince is { } since && now - since >= o.NotFoundAfter)
        {
            item.Attention = AttentionReason.NoReleaseFound;
        }
    }

    /// <summary>When a film came out as Radarr knows it: its first digital or physical release, else the cinema date.</summary>
    private static DateTimeOffset? ReleasedAt(RadarrMovie movie, DateTimeOffset now)
    {
        var home = new[] { movie.DigitalRelease, movie.PhysicalRelease }.Where(x => x <= now).Min();
        return home ?? (movie.InCinemas <= now ? movie.InCinemas : null);
    }

    /// <summary>
    /// Until when a film without a file and without a digital or physical date anywhere (Radarr, Seerr) keeps waiting,
    /// also when Radarr already calls it available: <see cref="CinemaOnlyWait"/> after its cinema date. Null for any other film.
    /// </summary>
    private static DateTimeOffset? CinemaOnlyUntil(RadarrMovie movie, TitleInfo? title) =>
        !movie.HasFile
        && (movie.DigitalRelease ?? movie.PhysicalRelease ?? title?.Digital ?? title?.Physical) is null
        && (movie.InCinemas ?? title?.ReleaseDate) is { } cinema
            ? cinema + CinemaOnlyWait
            : null;

    /// <summary>A film whose card says "download failed", "not monitored" or "missing": that wins over waiting as "cinema only".</summary>
    private static bool ShowsItsState(RadarrMovie movie, ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o) =>
        mem?.FailedAt is not null || ((!movie.Monitored || movie.LastSearchTime is null) && NotSearchedShows(s, mem, o, ServiceNames.Radarr));

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) => a is null ? b : b is null ? a : a > b ? a : b;

    /// <summary>Marks a card Radarr/Sonarr will not search for, once that app was read and the title had time to arrive there.</summary>
    private static void NotSearched(TrackedItem item, ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o, string arr, AttentionReason reason, string detail)
    {
        if (!NotSearchedShows(s, mem, o, arr))
        {
            return;
        }

        item.Attention = reason; // replaces "no release found": a search cannot find anything here
        item.AttentionDetail = detail;
    }

    private static bool NotSearchedShows(ServiceSnapshot s, ItemMemory? mem, ReconcileOptions o, string arr) =>
        s.ArrRead.Contains(arr) && !s.Unavailable.Contains(arr) && mem is not null && s.Now - mem.FirstSeen >= o.ArrMissingAfter;

    /// <summary>
    /// Approved in Seerr but not in Radarr/Sonarr yet, and not long enough to count as "only in Seerr": Seerr is
    /// still passing it on, so the card sits at "Approved" instead of "Searching".
    /// </summary>
    private static void StillApproved(TrackedItem item)
    {
        if (item.Attention == AttentionReason.NotInArr)
        {
            return;
        }

        item.Step = Step.Approved;
        item.SearchingSince = null;
        if (item.Attention == AttentionReason.NoReleaseFound)
        {
            item.Attention = AttentionReason.None;
        }
    }

    /// <summary>A running download whose bytes left have not changed for <see cref="ReconcileOptions.NoProgressAfter"/> shows "No progress".</summary>
    private static void Progressing(TrackedItem item, ReconcileOptions o, DateTimeOffset now)
    {
        if (item.Step != Step.Downloading || item.Attention != AttentionReason.None || item.TotalBytes <= 0)
        {
            o.ProgressSeen.Remove(item.Key);
            return;
        }

        if (!o.ProgressSeen.TryGetValue(item.Key, out var seen) || seen.LeftBytes != item.LeftBytes)
        {
            o.ProgressSeen[item.Key] = new BytesSeen(item.LeftBytes, now);
            return;
        }

        item.NoProgress = now - seen.Since >= o.NoProgressAfter;
    }

    private static void Apply(TrackedItem item, Snapshot d)
    {
        item.Step = d.Step;
        item.Progress = d.Progress;
        item.TotalBytes = d.TotalBytes;
        item.LeftBytes = d.LeftBytes;
        item.Eta = d.Eta;
        item.SlowUpdates = d.Slow;
        item.Stalled = d.Stalled;
        item.Attention = d.Attention;
        item.AttentionDetail = d.Detail;
    }

    /// <summary>One download's state from its arr queue record(s) and, when the plugin reads that client, the client job.</summary>
    private static Snapshot FromDownload(List<ArrQueueRecord> recs, ServiceSnapshot s)
    {
        var rec = recs[0];
        var id = ClientDownloadMapper.Key(rec.DownloadId ?? string.Empty);
        s.Jobs.TryGetValue(id, out var job);
        var tracked = rec.TrackedDownloadState ?? string.Empty;
        var status = rec.Status ?? string.Empty;
        var detail = Messages(rec);

        if (tracked is "failed" or "failedPending" || status == "failed" || job?.Phase == ClientPhase.Failed)
        {
            return new Snapshot(id, Step.Downloading, job?.Progress ?? 0, (long)rec.Size, (long)rec.Sizeleft, null, false, false,
                AttentionReason.DownloadFailed, job?.Detail ?? detail);
        }

        // Radarr reports some refusals as importPending with a warning (for example "Sample"), others as importBlocked.
        var refused = tracked == "importBlocked"
            || (tracked is "importPending" or "importing" && rec.TrackedDownloadStatus is "warning" or "error" && rec.StatusMessages.Count > 0);
        if (refused)
        {
            return new Snapshot(id, Step.Importing, 1, (long)rec.Size, 0, null, false, false, AttentionReason.ImportBlocked, detail);
        }

        if (tracked is "importPending" or "importing" or "imported")
        {
            return new Snapshot(id, Step.Importing, 1, (long)rec.Size, 0, null, false, false, AttentionReason.None, null);
        }

        if (job is not null)
        {
            var step = job.Phase switch
            {
                ClientPhase.Queued => Step.Grabbed,
                ClientPhase.Downloading or ClientPhase.Stalled => Step.Downloading,
                ClientPhase.Paused => Step.Paused,
                ClientPhase.Verifying => Step.Verifying,
                ClientPhase.Repairing => Step.Repairing,
                ClientPhase.Unpacking => Step.Unpacking,
                _ => Step.Importing, // Moving, Completed
            };
            var downloading = step is Step.Downloading or Step.Paused or Step.Grabbed;
            return new Snapshot(id, step, job.Progress, job.TotalBytes, downloading ? job.LeftBytes : 0, job.Eta, false,
                job.Phase == ClientPhase.Stalled, AttentionReason.None, null);
        }

        // A client the plugin does not read (or not configured): the arr queue only, about once a minute.
        var size = (long)rec.Size;
        var left = (long)rec.Sizeleft;
        var fromQueue = status switch
        {
            "paused" => Step.Paused,
            "queued" or "delay" or "downloadClientUnavailable" => Step.Grabbed,
            "completed" => Step.Importing,
            _ => Step.Downloading,
        };
        var stalled = status == "warning" && (rec.ErrorMessage?.Contains("stalled", StringComparison.OrdinalIgnoreCase) ?? false);
        return new Snapshot(id, fromQueue, size > 0 ? Math.Clamp(1 - ((double)left / size), 0, 1) : 0, size, left,
            ClientDownloadMapper.ParseClock(rec.Timeleft), true, stalled, AttentionReason.None, null);
    }

    private static List<DownloadRef> Refs(IEnumerable<ArrQueueRecord> recs, ServiceSnapshot s) => recs
        .GroupBy(r => ClientDownloadMapper.Key(r.DownloadId ?? string.Empty))
        .Select(g =>
        {
            var r = g.First();
            s.Jobs.TryGetValue(g.Key, out var job);
            return new DownloadRef(g.Key, job?.Client ?? GuessClient(r), r.DownloadClient, g.Select(x => x.Id).ToList(), r.Title, r.Indexer, r.Protocol, r.DownloadId ?? g.Key);
        })
        .ToList();

    private static ClientKind? GuessClient(ArrQueueRecord r) => r.Protocol switch
    {
        "usenet" => ClientKind.Sabnzbd,
        "torrent" => ClientKind.QBittorrent,
        _ => null,
    };

    private static void Unavailable(TrackedItem item, ServiceSnapshot s, string? arr)
    {
        if (item.Attention != AttentionReason.None || item.Step >= Step.Ready)
        {
            return;
        }

        if (arr is not null && s.Unavailable.Contains(arr))
        {
            item.Attention = AttentionReason.ArrUnavailable;
            item.AttentionDetail = arr;
            return;
        }

        foreach (var dl in item.Downloads)
        {
            var name = dl.Client switch
            {
                ClientKind.Sabnzbd => ServiceNames.Sabnzbd,
                ClientKind.QBittorrent => ServiceNames.QBittorrent,
                _ => null,
            };
            if (name is not null && s.Unavailable.Contains(name) && item.Step < Step.Importing)
            {
                item.Attention = AttentionReason.ClientUnavailable;
                item.AttentionDetail = name;
                return;
            }
        }
    }

    private static void Remember(TrackedItem item, Draft d, ItemMemory mem, DateTimeOffset now)
    {
        if (!mem.StepTimes.ContainsKey(item.Step))
        {
            mem.StepTimes[item.Step] = now;
        }

        foreach (var dl in item.Downloads)
        {
            if (mem.DownloadIdsSeen.Add(dl.DownloadId) && item.Attention != AttentionReason.DownloadFailed)
            {
                mem.FailedAt = null; // a new download started: the old failure is over
                mem.FailureDetail = null;
            }
        }

        if (item.Attention == AttentionReason.DownloadFailed && d.Records.Count > 0)
        {
            mem.FailedAt ??= now;
            mem.FailureDetail = item.AttentionDetail;
        }

        if (item.Step == Step.Ready)
        {
            mem.ReadyAt ??= now;
            mem.JellyfinItemId ??= item.JellyfinItemId;
            item.ReadyAt = mem.ReadyAt;
        }

        foreach (var e in item.Episodes)
        {
            mem.Episodes.Add(e.EpisodeNumber);
        }

        item.FirstSeen = mem.FirstSeen;
        item.PlaceholderPath = mem.PlaceholderPath;
        item.RetryAt ??= mem.WaitingUntil > now ? mem.WaitingUntil : null;
        mem.Last = Slim(item);
    }

    // What a card needs to continue without a live source. No progress, so the state file only changes on real changes.
    private static TrackedItem Slim(TrackedItem i) => new()
    {
        Key = i.Key,
        IsMovie = i.IsMovie,
        Title = i.Title,
        Year = i.Year,
        PosterPath = i.PosterPath,
        SeasonNumber = i.SeasonNumber,
        TmdbId = i.TmdbId,
        TvdbId = i.TvdbId,
        ImdbId = i.ImdbId,
        ArrOnly = i.ArrOnly,
        SeerrRequestIds = i.SeerrRequestIds,
        Requesters = i.Requesters,
        Step = i.Step,
        FirstSeen = i.FirstSeen,
    };

    /// <summary>
    /// The arr app's root folder of a title. Queue entries carry the title without <c>rootFolderPath</c> (only the
    /// movie/series endpoints fill it in), but a title's folder always sits directly in its root folder.
    /// </summary>
    /// <param name="rootFolderPath">Root folder as reported, if any.</param>
    /// <param name="path">The title's folder.</param>
    /// <returns>The root folder, or null when neither is known.</returns>
    internal static string? RootOf(string? rootFolderPath, string? path)
    {
        if (!string.IsNullOrWhiteSpace(rootFolderPath))
        {
            return rootFolderPath;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return cut > 0 ? trimmed[..cut] : null;
    }

    /// <summary>
    /// A film is expected at home: on its digital release (Radarr's, else Seerr's), else on its physical one. The cinema
    /// date is never the expected date; it is kept beside it, and can give an estimate while no home date is known.
    /// </summary>
    private static void HomeRelease(TrackedItem item, RadarrMovie? m, TitleInfo? t, DateTimeOffset now, ReconcileOptions o)
    {
        var (home, kind) = (m?.DigitalRelease ?? t?.Digital) is { } digital ? (digital, ReleaseKinds.Digital)
            : (m?.PhysicalRelease ?? t?.Physical) is { } physical ? (physical, ReleaseKinds.Physical)
            : ((DateTimeOffset?)null, (string?)null);
        var cinema = m?.InCinemas ?? t?.ReleaseDate;
        if (home is null && cinema is not null && o.EstimateAfterDays is { } days)
        {
            (home, kind) = (cinema.Value.AddDays(days), ReleaseKinds.Estimated);
        }
        else if (home <= now)
        {
            return; // already out at home: no date and no cinema note
        }

        item.CinemaRelease = cinema;
        if (home > now)
        {
            item.ExpectedRelease = home;
            item.ExpectedReleaseKind = kind;
        }
    }

    private static string? Messages(ArrQueueRecord r)
    {
        var parts = r.StatusMessages.SelectMany(m => m.Messages.Count > 0 ? m.Messages : [m.Title ?? string.Empty])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .ToList();
        if (!string.IsNullOrWhiteSpace(r.ErrorMessage))
        {
            parts.Insert(0, r.ErrorMessage);
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private static Guid? ParseUserId(string? id) =>
        Guid.TryParseExact(id, "N", out var g) || Guid.TryParse(id, CultureInfo.InvariantCulture, out g) ? g : null;

    private sealed record Snapshot(
        string DownloadId,
        Step Step,
        double Progress,
        long TotalBytes,
        long LeftBytes,
        TimeSpan? Eta,
        bool Slow,
        bool Stalled,
        AttentionReason Attention,
        string? Detail);

    private sealed class Draft(string key, bool isMovie, int? tmdb, int? tvdb, int? season)
    {
        public string Key { get; } = key;

        public bool IsMovie { get; } = isMovie;

        public int? TmdbId { get; } = tmdb;

        public int? TvdbId { get; } = tvdb;

        public int? Season { get; } = season;

        public List<SeerrRequest> Requests { get; } = [];

        public List<ArrQueueRecord> Records { get; } = [];

        public bool RecentlyGrabbed { get; set; }

        public bool FromMemoryOnly { get; set; }
    }
}

/// <summary>The bytes left of a running download and since when they have been the same.</summary>
/// <param name="LeftBytes">Bytes left.</param>
/// <param name="Since">First seen with this value.</param>
public sealed record BytesSeen(long LeftBytes, DateTimeOffset Since);

/// <summary>An item the reconciler stopped following: when, and the latest arr grab it knew then.</summary>
/// <param name="RemovedAt">When it was removed.</param>
/// <param name="LastGrab">Its latest grab in the arr history; the removal time when the read listed none.</param>
public sealed record RemovedItem(DateTimeOffset RemovedAt, DateTimeOffset LastGrab);
