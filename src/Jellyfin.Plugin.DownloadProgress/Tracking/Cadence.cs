namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>How often the tracking loop reads the services (spec: Speed).</summary>
public static class Cadence
{
    /// <summary>Client reads while someone watches: progress on screen within 2 s.</summary>
    public static readonly TimeSpan Live = TimeSpan.FromSeconds(1);

    /// <summary>Client reads while downloads run and nobody watches.</summary>
    public static readonly TimeSpan Unwatched = TimeSpan.FromSeconds(30);

    /// <summary>Full safety-net read while downloads run.</summary>
    public static readonly TimeSpan FullWhileActive = TimeSpan.FromMinutes(2);

    /// <summary>Full read while someone watches a card that has only arr-queue progress (other clients).</summary>
    public static readonly TimeSpan FullWhileSlowCards = TimeSpan.FromMinutes(1);

    /// <summary>Full safety-net read when nothing is downloading (webhooks do the rest).</summary>
    public static readonly TimeSpan FullIdle = TimeSpan.FromMinutes(30);

    /// <summary>Full read while an imported title waits for Jellyfin (the ready alert depends on it).</summary>
    public static readonly TimeSpan FullWhileAwaitingJellyfin = TimeSpan.FromMinutes(1);

    /// <summary>Interval of full reads.</summary>
    /// <param name="active">Downloads running (not stuck).</param>
    /// <param name="watched">Someone has a progress view open.</param>
    /// <param name="slowCards">A card relies on the arr queue for progress.</param>
    /// <param name="awaitingJellyfin">An imported title is not in Jellyfin yet.</param>
    /// <returns>Interval.</returns>
    public static TimeSpan FullEvery(bool active, bool watched, bool slowCards, bool awaitingJellyfin = false) =>
        awaitingJellyfin ? FullWhileAwaitingJellyfin
        : !active ? FullIdle
        : watched && slowCards ? FullWhileSlowCards
        : FullWhileActive;

    /// <summary>
    /// Whether any download is really moving: grabbed up to importing, and not stuck on a failure or a refused
    /// import (those can sit in the queue for weeks and must not keep the plugin polling).
    /// </summary>
    /// <param name="items">Cards.</param>
    /// <returns>True when active.</returns>
    public static bool IsActive(IEnumerable<TrackedItem> items) =>
        items.Any(i => i.Step is >= Step.Grabbed and <= Step.Importing
            && i.Attention is not (AttentionReason.DownloadFailed or AttentionReason.ImportBlocked));

    /// <summary>Whether an imported title still waits for Jellyfin.</summary>
    /// <param name="items">Cards.</param>
    /// <returns>True when one waits.</returns>
    public static bool AwaitingJellyfin(IEnumerable<TrackedItem> items) =>
        items.Any(i => i.Step == Step.WaitingForJellyfin || i.Episodes.Any(e => e.Step == Step.WaitingForJellyfin));

    /// <summary>Interval of client-only reads, or null for none.</summary>
    /// <param name="active">Downloads in a queue.</param>
    /// <param name="watched">Someone has a progress view open.</param>
    /// <returns>Interval or null.</returns>
    public static TimeSpan? ClientEvery(bool active, bool watched) => active ? (watched ? Live : Unwatched) : null;
}
