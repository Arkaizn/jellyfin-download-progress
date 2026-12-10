using System.Globalization;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>What a download client says about one job, in the plugin's own terms.</summary>
public enum ClientPhase
{
    /// <summary>Not started yet (queued in the client).</summary>
    Queued,

    /// <summary>Transferring data.</summary>
    Downloading,

    /// <summary>Paused or stopped in the client.</summary>
    Paused,

    /// <summary>Torrent without peers.</summary>
    Stalled,

    /// <summary>Checking files (par2 verify, torrent check).</summary>
    Verifying,

    /// <summary>Par2 repair.</summary>
    Repairing,

    /// <summary>Extracting archives.</summary>
    Unpacking,

    /// <summary>Moving to the completed folder, or running a script.</summary>
    Moving,

    /// <summary>Done in the client (Radarr/Sonarr import next).</summary>
    Completed,

    /// <summary>Failed in the client.</summary>
    Failed,
}

/// <summary>Which client a job is in.</summary>
public enum ClientKind
{
    /// <summary>SABnzbd.</summary>
    Sabnzbd,

    /// <summary>qBittorrent.</summary>
    QBittorrent,
}

/// <summary>One job in a download client, keyed by the id Radarr/Sonarr store (upper case).</summary>
/// <param name="DownloadId">nzo_id or info hash, upper case.</param>
/// <param name="Client">Client.</param>
/// <param name="Phase">Phase.</param>
/// <param name="Progress">0..1 for the current phase (download progress; repair/unpack percent when known).</param>
/// <param name="TotalBytes">Total size.</param>
/// <param name="LeftBytes">Bytes left to download.</param>
/// <param name="Eta">Time left for the download, when the client knows.</param>
/// <param name="Detail">Client's own text (action line, failure message): admin only.</param>
public sealed record ClientDownload(
    string DownloadId,
    ClientKind Client,
    ClientPhase Phase,
    double Progress,
    long TotalBytes,
    long LeftBytes,
    TimeSpan? Eta,
    string? Detail);

/// <summary>Maps client API responses to <see cref="ClientDownload"/>.</summary>
public static class ClientDownloadMapper
{
    private const long QbitUnknownEta = 8_640_000;

    /// <summary>Normalizes a download id for matching (Radarr/Sonarr store torrent hashes in upper case).</summary>
    /// <param name="id">Id.</param>
    /// <returns>Upper case id.</returns>
    public static string Key(string id) => (id ?? string.Empty).Trim().ToUpperInvariant();

    /// <summary>Maps SABnzbd queue and history. History wins for a job in both (it moved on).</summary>
    /// <param name="queue">Queue response.</param>
    /// <param name="history">History response.</param>
    /// <returns>Jobs by key.</returns>
    public static Dictionary<string, ClientDownload> FromSabnzbd(SabQueueResponse? queue, SabHistoryResponse? history)
    {
        var result = new Dictionary<string, ClientDownload>(StringComparer.Ordinal);
        var queuePaused = queue?.Queue.Paused == true;
        foreach (var s in queue?.Queue.Slots ?? [])
        {
            var total = (long)(s.Mb * 1024 * 1024);
            var left = (long)(s.Mbleft * 1024 * 1024);
            var phase = SabQueuePhase(s.Status);
            if (queuePaused && phase is ClientPhase.Downloading or ClientPhase.Queued)
            {
                phase = ClientPhase.Paused;
            }

            result[Key(s.NzoId)] = new ClientDownload(
                Key(s.NzoId), ClientKind.Sabnzbd, phase, Math.Clamp(s.Percentage / 100.0, 0, 1), total, left,
                phase == ClientPhase.Downloading ? ParseClock(s.Timeleft) : null, null);
        }

        foreach (var h in history?.History.Slots ?? [])
        {
            var phase = SabHistoryPhase(h.Status);
            if (phase is null)
            {
                continue;
            }

            result[Key(h.NzoId)] = new ClientDownload(
                Key(h.NzoId), ClientKind.Sabnzbd, phase.Value, PercentFrom(h.ActionLine) ?? (phase == ClientPhase.Completed ? 1 : 0),
                h.Bytes, 0, null, phase == ClientPhase.Failed ? h.FailMessage : h.ActionLine);
        }

        return result;
    }

    /// <summary>Maps qBittorrent torrents.</summary>
    /// <param name="torrents">Torrents.</param>
    /// <returns>Jobs by key.</returns>
    public static Dictionary<string, ClientDownload> FromQbittorrent(IEnumerable<QbitTorrent>? torrents)
    {
        var result = new Dictionary<string, ClientDownload>(StringComparer.Ordinal);
        foreach (var t in torrents ?? [])
        {
            var phase = QbitPhase(t.State, t.Progress);
            result[Key(t.Hash)] = new ClientDownload(
                Key(t.Hash), ClientKind.QBittorrent, phase, Math.Clamp(t.Progress, 0, 1), t.Size, Math.Max(0, t.AmountLeft),
                phase == ClientPhase.Downloading && t.Eta > 0 && t.Eta < QbitUnknownEta ? TimeSpan.FromSeconds(t.Eta) : null,
                phase == ClientPhase.Failed ? t.State : null);
        }

        return result;
    }

    internal static ClientPhase SabQueuePhase(string? status) => status?.ToUpperInvariant() switch
    {
        "DOWNLOADING" or "FETCHING" or "GRABBING" or "PROPAGATING" => ClientPhase.Downloading,
        "PAUSED" => ClientPhase.Paused,
        "CHECKING" or "QUICKCHECK" => ClientPhase.Verifying,
        _ => ClientPhase.Queued,
    };

    internal static ClientPhase? SabHistoryPhase(string? status) => status?.ToUpperInvariant() switch
    {
        "QUEUED" or "VERIFYING" or "QUICKCHECK" => ClientPhase.Verifying,
        "REPAIRING" => ClientPhase.Repairing,
        "EXTRACTING" => ClientPhase.Unpacking,
        "MOVING" or "RUNNING" => ClientPhase.Moving,
        "COMPLETED" => ClientPhase.Completed,
        "FAILED" => ClientPhase.Failed,
        _ => null, // Deleted and unknown values: not a job any more
    };

    internal static ClientPhase QbitPhase(string? state, double progress) => state switch
    {
        "downloading" or "forcedDL" or "metaDL" or "forcedMetaDL" or "allocating" => ClientPhase.Downloading,
        "stalledDL" => ClientPhase.Stalled,
        "pausedDL" or "stoppedDL" => ClientPhase.Paused,
        "queuedDL" => ClientPhase.Queued,
        "checkingDL" or "checkingUP" or "checkingResumeData" => progress >= 1 ? ClientPhase.Completed : ClientPhase.Verifying,
        "moving" => ClientPhase.Moving,
        "uploading" or "stalledUP" or "forcedUP" or "queuedUP" or "pausedUP" or "stoppedUP" => ClientPhase.Completed,
        "error" or "missingFiles" => ClientPhase.Failed,
        _ => progress >= 1 ? ClientPhase.Completed : ClientPhase.Queued,
    };

    /// <summary>Parses "h:mm:ss" or "d:hh:mm:ss" (SABnzbd) and "hh:mm:ss" / "d.hh:mm:ss" (arr).</summary>
    /// <param name="value">Text.</param>
    /// <returns>The span, or null.</returns>
    internal static TimeSpan? ParseClock(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var parts = value.Replace('.', ':').Split(':');
        if (parts.Length is < 2 or > 4)
        {
            return null;
        }

        var n = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!long.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out n[i]))
            {
                return null;
            }
        }

        // From the right: seconds, minutes, hours, days.
        long[] unit = [1, 60, 3600, 86400];
        long seconds = 0;
        for (var i = 0; i < n.Length; i++)
        {
            seconds += n[n.Length - 1 - i] * unit[i];
        }

        return seconds > 0 ? TimeSpan.FromSeconds(seconds) : null;
    }

    private static double? PercentFrom(string? actionLine)
    {
        if (string.IsNullOrEmpty(actionLine))
        {
            return null;
        }

        var pct = actionLine.IndexOf('%', StringComparison.Ordinal);
        if (pct < 0)
        {
            return FractionFrom(actionLine);
        }

        var start = pct;
        while (start > 0 && (char.IsAsciiDigit(actionLine[start - 1]) || actionLine[start - 1] == '.'))
        {
            start--;
        }

        return double.TryParse(actionLine.AsSpan(start, pct - start), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? Math.Clamp(v / 100.0, 0, 1)
            : null;
    }

    // "Verifying: 04/09" -> 4/9
    private static double? FractionFrom(string text)
    {
        var slash = text.LastIndexOf('/');
        if (slash <= 0 || slash == text.Length - 1)
        {
            return null;
        }

        var start = slash;
        while (start > 0 && char.IsAsciiDigit(text[start - 1]))
        {
            start--;
        }

        var end = slash + 1;
        while (end < text.Length && char.IsAsciiDigit(text[end]))
        {
            end++;
        }

        return int.TryParse(text.AsSpan(start, slash - start), NumberStyles.None, CultureInfo.InvariantCulture, out var a)
            && int.TryParse(text.AsSpan(slash + 1, end - slash - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var b)
            && b > 0
                ? Math.Clamp((double)a / b, 0, 1)
                : null;
    }
}
