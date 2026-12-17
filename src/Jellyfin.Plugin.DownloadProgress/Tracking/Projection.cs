using System.Globalization;
using Jellyfin.Plugin.DownloadProgress.Api;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Builds what one user may see. Normal users never get requester names, release names, indexers, client names,
/// paths or the services' own error texts: those fields are left out here, on the server.
/// </summary>
public static class Projection
{
    private const string PosterBase = "https://image.tmdb.org/t/p/w342";

    /// <summary>Projects the state for a user.</summary>
    /// <param name="state">State.</param>
    /// <param name="userId">Caller.</param>
    /// <param name="isAdmin">Whether the caller is an admin.</param>
    /// <param name="links">Radarr/Sonarr addresses for admins' links.</param>
    /// <param name="canSee">For a normal user: whether a title is in a library they can open. Admins see all.</param>
    /// <param name="noAccess">For a normal user: their own request in a library they cannot open; kept without any Jellyfin id.</param>
    /// <returns>The response.</returns>
    public static DownloadsResponse For(TrackingState state, Guid userId, bool isAdmin, ArrLinks? links = null, Func<TrackedItem, bool>? canSee = null, Func<TrackedItem, bool>? noAccess = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        var cards = new List<CardDto>();
        foreach (var i in state.Items)
        {
            if (isAdmin || canSee is null || canSee(i))
            {
                cards.Add(Card(i, userId, isAdmin, links));
            }
            else if (noAccess?.Invoke(i) == true)
            {
                var c = Card(i, userId, isAdmin, links);
                c.NoAccess = true;
                c.ItemId = null;
                c.LibraryItemId = null;
                c.BarItemIds = [];
                cards.Add(c);
            }
        }

        cards = cards.OrderByDescending(c => c.Mine).ToList();
        return new DownloadsResponse
        {
            Version = state.Version,
            IsAdmin = isAdmin,
            Unavailable = isAdmin ? state.Unavailable.Order(StringComparer.Ordinal).ToList() : state.Unavailable.Count > 0 ? ["service"] : [],
            Items = cards,
        };
    }

    /// <summary>Projects one card.</summary>
    /// <param name="i">Item.</param>
    /// <param name="userId">Caller.</param>
    /// <param name="isAdmin">Admin.</param>
    /// <param name="links">Radarr/Sonarr addresses for admins' links.</param>
    /// <returns>The card.</returns>
    public static CardDto Card(TrackedItem i, Guid userId, bool isAdmin, ArrLinks? links = null)
    {
        ArgumentNullException.ThrowIfNull(i);
        return new CardDto
        {
            Key = i.Key,
            Kind = i.IsMovie ? "movie" : "season",
            Title = i.Title,
            Year = i.Year,
            Season = i.SeasonNumber,
            PosterUrl = PosterUrl(i.PosterPath),
            ItemId = i.Step == Step.Ready ? i.JellyfinItemId : null,
            LibraryItemId = i.LibraryItemId,
            BarItemIds = i.Step is Step.Ready or Step.PendingApproval || i.Tab is Tab.Waiting || i.NotFound ? [] : i.BarItemIds,
            Tab = i.Tab.ToString(),
            // "Grabbed" stays an inner stage (order, cadence, placeholders); people only ever see Downloading (decision 4)
            Step = (i.Step == Step.Grabbed ? Step.Downloading : i.Step).ToString(),
            Attention = i.Attention == AttentionReason.None ? null : i.Attention.ToString(),
            AttentionDetail = isAdmin ? i.AttentionDetail : null,
            Progress = Math.Round(i.Progress, 4),
            TotalBytes = i.TotalBytes,
            LeftBytes = i.LeftBytes,
            EtaSeconds = i.Eta is { } eta ? (long)eta.TotalSeconds : null,
            SlowUpdates = i.SlowUpdates,
            Stalled = i.Stalled,
            NoProgress = i.NoProgress,
            Mine = userId != Guid.Empty && i.Requesters.Any(r => r.JellyfinUserId == userId),
            ArrOnly = i.ArrOnly,
            Requesters = isAdmin ? i.Requesters.Select(r => r.DisplayName ?? "?").ToList() : null,
            Summary = i.IsMovie ? null : SeasonSummary.From(i.Episodes),
            Episodes = i.IsMovie ? null : i.Episodes.Select(e => new EpisodeDto(e.EpisodeNumber, e.Title, SeasonSummary.StateName(e.Step), Math.Round(e.Progress, 4), e.AirDate)).ToList(),
            ExpectedRelease = i.ExpectedRelease,
            ExpectedReleaseKind = i.ExpectedReleaseKind,
            CinemaRelease = i.CinemaRelease,
            SearchingSince = i.Step == Step.Searching ? i.SearchingSince : null,
            RetryAt = AdminActions.IsOnHold(i.RetryAt) ? null : i.RetryAt,
            OnHold = AdminActions.IsOnHold(i.RetryAt),
            ReadyAt = i.ReadyAt,
            ArrUrl = isAdmin ? links?.Page(i) : null,
            ArrQueueUrl = isAdmin ? links?.Queue(i) : null,
            ClientName = isAdmin ? links?.Client(i)?.Name : null,
            ClientUrl = isAdmin ? links?.Client(i)?.Url : null,
            Downloads = isAdmin ? i.Downloads.Select(d => new DownloadDto(d.ReleaseTitle, d.Indexer, d.ClientName, d.Protocol)).ToList() : null,
        };
    }

    /// <summary>Only a plain TMDB path ("/abc.jpg") becomes a URL; anything else is dropped.</summary>
    /// <param name="path">Poster path.</param>
    /// <returns>URL or null.</returns>
    internal static string? PosterUrl(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 100 || path[0] != '/' || path.IndexOf('/', 1) >= 0)
        {
            return null;
        }

        foreach (var ch in path.AsSpan(1))
        {
            if (!(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '-'))
            {
                return null;
            }
        }

        return string.Create(CultureInfo.InvariantCulture, $"{PosterBase}{path}");
    }
}
