namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Where a title is in the chain. Order matters: later steps are further along.</summary>
public enum Step
{
    /// <summary>Requested in Seerr, waiting for an admin.</summary>
    PendingApproval = 0,

    /// <summary>Approved, released, no download yet (Radarr/Sonarr searching).</summary>
    Searching = 1,

    /// <summary>Not released yet, or marked "waiting for release" by an admin.</summary>
    WaitingForRelease = 2,

    /// <summary>Sent to the download client, not transferring yet.</summary>
    Grabbed = 3,

    /// <summary>Downloading.</summary>
    Downloading = 4,

    /// <summary>Paused in the download client.</summary>
    Paused = 5,

    /// <summary>Par2 verify or torrent check.</summary>
    Verifying = 6,

    /// <summary>Par2 repair.</summary>
    Repairing = 7,

    /// <summary>Extracting.</summary>
    Unpacking = 8,

    /// <summary>Done in the client; Radarr/Sonarr importing.</summary>
    Importing = 9,

    /// <summary>Imported by Radarr/Sonarr; Jellyfin has not indexed it yet.</summary>
    WaitingForJellyfin = 10,

    /// <summary>Playable in Jellyfin.</summary>
    Ready = 11,
}

/// <summary>Why a card needs attention.</summary>
public enum AttentionReason
{
    /// <summary>Nothing wrong.</summary>
    None = 0,

    /// <summary>The download failed.</summary>
    DownloadFailed,

    /// <summary>Radarr/Sonarr cannot import the finished download.</summary>
    ImportBlocked,

    /// <summary>Released and approved, but nothing was found for a long time.</summary>
    NoReleaseFound,

    /// <summary>The download client does not answer.</summary>
    ClientUnavailable,

    /// <summary>Radarr or Sonarr does not answer.</summary>
    ArrUnavailable,

    /// <summary>Imported, but Jellyfin has not shown the real item for too long.</summary>
    NotInJellyfin,

    /// <summary>Approved, but Radarr/Sonarr does not have the title (or this season): nothing searches for it.</summary>
    NotInArr,

    /// <summary>Radarr/Sonarr has it but does not monitor it: nothing searches for it.</summary>
    NotMonitored,
}

/// <summary>The Downloads page tabs.</summary>
public enum Tab
{
    /// <summary>Grabbed up to importing, and needs attention.</summary>
    Active,

    /// <summary>Pending approval, or approved and searching.</summary>
    Requested,

    /// <summary>Not released yet or marked waiting.</summary>
    Waiting,

    /// <summary>Finished in the last retention window.</summary>
    Ready,

    /// <summary>Released and searched for a long time without a release.</summary>
    NotFound,
}
