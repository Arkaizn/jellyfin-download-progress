using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// Decides which alerts a reconcile causes, once each. Pure: it runs inside the reconcile, and the flags it sets
/// on the memory are saved with it, so a restart neither repeats nor loses an alert, and a failed send is dropped
/// (spec: retried a few times, then dropped) rather than repeated forever.
/// </summary>
public static class AlertPlanner
{
    /// <summary>How long a card must be free of trouble before the same trouble alerts again.</summary>
    public static readonly TimeSpan AttentionCooldown = TimeSpan.FromMinutes(10);

    private const string PosterBase = "https://image.tmdb.org/t/p/w342";

    /// <summary>Plans the alerts for one reconcile.</summary>
    /// <param name="items">Cards.</param>
    /// <param name="memory">Memory (flags updated in place).</param>
    /// <param name="now">Now.</param>
    /// <returns>Alerts, in card order.</returns>
    public static IReadOnlyList<Alert> Plan(IReadOnlyList<TrackedItem> items, IDictionary<string, ItemMemory> memory, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(memory);
        var alerts = new List<Alert>();
        foreach (var item in items)
        {
            if (!memory.TryGetValue(item.Key, out var mem))
            {
                continue;
            }

            if (!mem.AlertsInitialized)
            {
                Baseline(item, mem); // state from before alerts existed: what is already true is not news
                continue;
            }

            if (item.Step == Step.PendingApproval && !mem.PendingAlerted)
            {
                mem.PendingAlerted = true;
                alerts.Add(Make(AlertKind.PendingApproval, item));
            }

            Attention(item, mem, now, alerts);

            if (item.IsMovie)
            {
                if (item.Step == Step.Ready && item.JellyfinItemId is not null && !mem.ReadyAlertSent)
                {
                    mem.ReadyAlertSent = true;
                    alerts.Add(Make(AlertKind.Ready, item));
                }
            }
            else
            {
                var fresh = ReadyEpisodes(item).Where(e => !mem.EpisodesAnnounced.Contains(e)).Order().ToList();
                if (fresh.Count > 0)
                {
                    mem.EpisodesAnnounced.UnionWith(fresh);
                    alerts.Add(Make(AlertKind.EpisodesReady, item) with { Episodes = fresh });
                }
            }
        }

        return Outages(alerts);
    }

    // An unreachable service puts every card on it into "needs attention": admins hear about the service once.
    private static List<Alert> Outages(List<Alert> alerts)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Alert>();
        foreach (var a in alerts)
        {
            if (a.Kind == AlertKind.Attention && a.Reason is AttentionReason.ClientUnavailable or AttentionReason.ArrUnavailable)
            {
                var service = string.IsNullOrEmpty(a.Service) ? "A service" : a.Service;
                if (seen.Add(service))
                {
                    result.Add(a with { Key = "service:" + service, Title = service, Year = null, SeasonNumber = null, PosterUrl = null, Requesters = [] });
                }

                continue;
            }

            result.Add(a);
        }

        return result;
    }

    private static void Attention(TrackedItem item, ItemMemory mem, DateTimeOffset now, List<Alert> alerts)
    {
        if (item.Attention == AttentionReason.None)
        {
            mem.AttentionClearSince ??= now;
            if (now - mem.AttentionClearSince >= AttentionCooldown)
            {
                mem.AttentionAlerted = AttentionReason.None;
            }

            return;
        }

        mem.AttentionClearSince = null;
        if (item.Attention == mem.AttentionAlerted)
        {
            return; // same trouble, or it flapped back within the cooldown
        }

        if (item.NotSearched || item.Tab == Tab.NotFound)
        {
            mem.AttentionAlerted = item.Attention; // a lasting setup state shown on the page, not news worth a push
            return;
        }

        mem.AttentionAlerted = item.Attention;
        alerts.Add(Make(AlertKind.Attention, item));
    }

    private static void Baseline(TrackedItem item, ItemMemory mem)
    {
        mem.AlertsInitialized = true;
        mem.PendingAlerted = true;
        mem.AttentionAlerted = item.Attention;
        mem.ReadyAlertSent = item.Step == Step.Ready;
        mem.EpisodesAnnounced.UnionWith(ReadyEpisodes(item));
    }

    private static IEnumerable<int> ReadyEpisodes(TrackedItem item) =>
        item.Episodes.Where(e => e.Step == Step.Ready).Select(e => e.EpisodeNumber);

    private static Alert Make(AlertKind kind, TrackedItem i) => new(
        kind,
        i.Key,
        i.Title,
        i.Year,
        i.IsMovie ? null : i.SeasonNumber,
        i.PosterPath is { Length: > 1 } p && p[0] == '/' && !p.Contains("..", StringComparison.Ordinal) ? PosterBase + p : null,
        i.JellyfinItemId,
        i.Requesters.ToList(),
        i.Attention,
        [])
    {
        Service = i.Attention is AttentionReason.ClientUnavailable or AttentionReason.ArrUnavailable ? i.AttentionDetail : null,
    };
}
