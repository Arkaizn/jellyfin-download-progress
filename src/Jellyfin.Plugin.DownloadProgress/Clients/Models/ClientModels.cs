using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Clients.Models;

#pragma warning disable CA1002, CA2227 // plain DTOs mirroring the SABnzbd and qBittorrent APIs

/// <summary>SABnzbd <c>mode=queue</c>.</summary>
public sealed class SabQueueResponse
{
    /// <summary>Gets or sets the queue.</summary>
    public SabQueueBody Queue { get; set; } = new();
}

/// <summary>SABnzbd queue.</summary>
public sealed class SabQueueBody
{
    /// <summary>Gets or sets whether the whole queue is paused.</summary>
    public bool Paused { get; set; }

    /// <summary>Gets or sets the slots.</summary>
    public List<SabQueueSlot> Slots { get; set; } = [];
}

/// <summary>A job still downloading (or queued/paused).</summary>
public sealed class SabQueueSlot
{
    /// <summary>Gets or sets the job id.</summary>
    [JsonPropertyName("nzo_id")]
    public string NzoId { get; set; } = string.Empty;

    /// <summary>Gets or sets the job name.</summary>
    public string? Filename { get; set; }

    /// <summary>Gets or sets Downloading, Queued, Paused, Fetching, Grabbing, Propagating, Checking.</summary>
    public string? Status { get; set; }

    /// <summary>Gets or sets the total size in MB.</summary>
    public double Mb { get; set; }

    /// <summary>Gets or sets the MB left.</summary>
    public double Mbleft { get; set; }

    /// <summary>Gets or sets the percentage.</summary>
    public double Percentage { get; set; }

    /// <summary>Gets or sets the time left, "h:mm:ss".</summary>
    public string? Timeleft { get; set; }

    /// <summary>Gets or sets the direct unpack progress text, if any.</summary>
    [JsonPropertyName("direct_unpack")]
    public string? DirectUnpack { get; set; }
}

/// <summary>SABnzbd <c>mode=history</c>.</summary>
public sealed class SabHistoryResponse
{
    /// <summary>Gets or sets the history.</summary>
    public SabHistoryBody History { get; set; } = new();
}

/// <summary>SABnzbd history.</summary>
public sealed class SabHistoryBody
{
    /// <summary>Gets or sets the slots, newest first.</summary>
    public List<SabHistorySlot> Slots { get; set; } = [];
}

/// <summary>A job in post-processing or finished.</summary>
public sealed class SabHistorySlot
{
    /// <summary>Gets or sets the job id.</summary>
    [JsonPropertyName("nzo_id")]
    public string NzoId { get; set; } = string.Empty;

    /// <summary>Gets or sets the name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets Queued, Verifying, Repairing, Extracting, Moving, Running, Completed, Failed.</summary>
    public string? Status { get; set; }

    /// <summary>Gets or sets the size in bytes.</summary>
    public long Bytes { get; set; }

    /// <summary>Gets or sets the live action text, for example "Repairing: 100%" (admin only).</summary>
    [JsonPropertyName("action_line")]
    public string? ActionLine { get; set; }

    /// <summary>Gets or sets the failure text (admin only).</summary>
    [JsonPropertyName("fail_message")]
    public string? FailMessage { get; set; }

    /// <summary>Gets or sets the seconds spent downloading.</summary>
    [JsonPropertyName("download_time")]
    public long DownloadTime { get; set; }

    /// <summary>Gets or sets the seconds spent post-processing.</summary>
    [JsonPropertyName("postproc_time")]
    public long PostprocTime { get; set; }

    /// <summary>Gets or sets the unix time completed.</summary>
    public long Completed { get; set; }

    /// <summary>Gets or sets the post-processing stages the job went through (only their names are used).</summary>
    [JsonPropertyName("stage_log")]
    public List<SabStage> StageLog { get; set; } = [];
}

/// <summary>One post-processing stage of a finished job.</summary>
public sealed class SabStage
{
    /// <summary>Gets or sets the stage name: Source, Download, Repair, Unpack, …</summary>
    public string? Name { get; set; }
}

/// <summary>One qBittorrent torrent (<c>/api/v2/torrents/info</c>).</summary>
public sealed class QbitTorrent
{
    /// <summary>Gets or sets the info hash (lower case).</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Gets or sets the name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the state.</summary>
    public string? State { get; set; }

    /// <summary>Gets or sets progress 0..1.</summary>
    public double Progress { get; set; }

    /// <summary>Gets or sets the total size.</summary>
    public long Size { get; set; }

    /// <summary>Gets or sets the bytes left.</summary>
    [JsonPropertyName("amount_left")]
    public long AmountLeft { get; set; }

    /// <summary>Gets or sets the ETA in seconds (8640000 = unknown).</summary>
    public long Eta { get; set; }

    /// <summary>Gets or sets the download speed in bytes/s.</summary>
    public long Dlspeed { get; set; }

    /// <summary>Gets or sets the category.</summary>
    public string? Category { get; set; }
}
