namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>The states of the "On its way" home row, left to right; each can be hidden in the settings.</summary>
public static class RowStates
{
    /// <summary>The state names, in row order (the web client groups cards the same way).</summary>
    public static readonly IReadOnlyList<string> All =
        ["Ready", "Importing", "Unpacking", "Downloading", "Grabbed", "Approved", "Requested", "Waiting"];
}
