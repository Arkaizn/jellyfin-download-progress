namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>The groups of the "On its way" home row, left to right; each can be hidden in the settings.</summary>
public static class RowStates
{
    /// <summary>The group names, in row order (the web client groups cards the same way).</summary>
    public static readonly IReadOnlyList<string> All =
        ["Importing", "Unpacking", "Downloading", "Approved", "Requested", "Ready", "Waiting"];

    /// <summary>Saved hidden groups in today's names and order: "Grabbed" (0.3) is now part of "Downloading"; unknown names go.</summary>
    /// <param name="saved">Saved names.</param>
    /// <returns>Known names, in row order.</returns>
    public static IEnumerable<string> Normalize(IEnumerable<string> saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var set = saved.Select(s => s == "Grabbed" ? "Downloading" : s).ToHashSet(StringComparer.Ordinal);
        return All.Where(set.Contains);
    }
}
