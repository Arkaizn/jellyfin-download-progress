namespace Jellyfin.Plugin.DownloadProgress.Tracking;

#pragma warning disable CA2227 // persisted as JSON

/// <summary>
/// What only the plugin knows about an item and must survive a restart: when steps happened, alerts sent,
/// the admin's waiting mark, placeholders. Everything else is rebuilt from the services.
/// </summary>
public sealed class ItemMemory
{
    /// <summary>Gets or sets the item key.</summary>
    public string Key { get; set; } = string.Empty;

    /// <summary>Gets or sets when the plugin first saw the item.</summary>
    public DateTimeOffset FirstSeen { get; set; }

    /// <summary>Gets or sets when each step was first reached.</summary>
    public Dictionary<Step, DateTimeOffset> StepTimes { get; set; } = [];

    /// <summary>Gets or sets when the item became ready.</summary>
    public DateTimeOffset? ReadyAt { get; set; }

    /// <summary>Gets or sets whether the ready alert went out.</summary>
    public bool ReadyAlertSent { get; set; }

    /// <summary>Gets or sets the episode numbers already announced as ready (seasons).</summary>
    public HashSet<int> EpisodesAnnounced { get; set; } = [];

    /// <summary>Gets or sets the admin's "waiting for release" retry date.</summary>
    public DateTimeOffset? WaitingUntil { get; set; }

    /// <summary>Gets or sets the last download failure seen, cleared when a new download starts.</summary>
    public DateTimeOffset? FailedAt { get; set; }

    /// <summary>Gets or sets the failure text (admin only).</summary>
    public string? FailureDetail { get; set; }

    /// <summary>Gets or sets the download ids seen (a new one clears a failure).</summary>
    public HashSet<string> DownloadIdsSeen { get; set; } = [];

    /// <summary>Gets or sets when the arr app reported the import.</summary>
    public DateTimeOffset? ImportedAt { get; set; }

    /// <summary>Gets or sets whether it was already in the library when first seen.</summary>
    public bool AlreadyInLibrary { get; set; }

    /// <summary>Gets or sets the placeholder folder, if one was written.</summary>
    public string? PlaceholderPath { get; set; }

    /// <summary>Gets or sets the real Jellyfin item, once found.</summary>
    public Guid? JellyfinItemId { get; set; }

    /// <summary>Gets or sets the Jellyfin ids of the placeholder's items (film, or series and season), for poster bars.</summary>
    public List<Guid> PlaceholderItemIds { get; set; } = [];

    /// <summary>Gets or sets the episode numbers followed (arr-only seasons: those that were in the queue).</summary>
    public HashSet<int> Episodes { get; set; } = [];

    /// <summary>Gets or sets the card as last built, so a Ready card outlives its Seerr request for the retention window.</summary>
    public TrackedItem? Last { get; set; }

    /// <summary>Gets or sets whether the admin "needs attention" alert went out for the current problem.</summary>
    public AttentionReason AttentionAlerted { get; set; }

    /// <summary>Gets or sets a value indicating whether alerts are tracked for this item (false: memory from before alerts, baselined once).</summary>
    public bool AlertsInitialized { get; set; }

    /// <summary>Gets or sets a value indicating whether admins were told about the pending request.</summary>
    public bool PendingAlerted { get; set; }

    /// <summary>Gets or sets since when the card is free of trouble (the same trouble alerts again only after a while).</summary>
    public DateTimeOffset? AttentionClearSince { get; set; }

    /// <summary>Gets or sets the failed downloads already taken from the arr history (each counts once).</summary>
    public HashSet<string> FailuresSeen { get; set; } = [];
}
