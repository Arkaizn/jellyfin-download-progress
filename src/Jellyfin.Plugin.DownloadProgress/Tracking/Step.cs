using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Where a title is in the chain. Order matters: later steps are further along. Saved by name
/// (<see cref="StepJsonConverter"/>), so new steps can sit anywhere in the order.
/// </summary>
[JsonConverter(typeof(StepJsonConverter))]
public enum Step
{
    /// <summary>Requested in Seerr, waiting for an admin.</summary>
    PendingApproval = 0,

    /// <summary>Approved in Seerr; Radarr/Sonarr does not show it yet (Seerr is passing it on).</summary>
    Approved = 1,

    /// <summary>Approved, released, no download yet (Radarr/Sonarr searching).</summary>
    Searching = 2,

    /// <summary>Not released yet, or marked "waiting for release" by an admin.</summary>
    WaitingForRelease = 3,

    /// <summary>Sent to the download client, not transferring yet.</summary>
    Grabbed = 4,

    /// <summary>Downloading.</summary>
    Downloading = 5,

    /// <summary>Paused in the download client.</summary>
    Paused = 6,

    /// <summary>Par2 verify or torrent check.</summary>
    Verifying = 7,

    /// <summary>Par2 repair.</summary>
    Repairing = 8,

    /// <summary>Extracting.</summary>
    Unpacking = 9,

    /// <summary>Done in the client; Radarr/Sonarr importing.</summary>
    Importing = 10,

    /// <summary>Imported by Radarr/Sonarr; Jellyfin has not indexed it yet.</summary>
    WaitingForJellyfin = 11,

    /// <summary>Playable in Jellyfin.</summary>
    Ready = 12,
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

    /// <summary>Monitored and released, no file, and Radarr/Sonarr never searched for it: nothing searches until someone starts a search.</summary>
    Missing,
}

/// <summary>The Downloads page tabs.</summary>
public enum Tab
{
    /// <summary>Approved and searching (also past "not found"), downloading up to adding to Jellyfin, and problems.</summary>
    Active,

    /// <summary>Waiting for an admin: pending approval, or approved but nothing searches for it.</summary>
    Requested,

    /// <summary>Not released yet or marked waiting.</summary>
    Waiting,

    /// <summary>Finished in the last retention window.</summary>
    Ready,
}
