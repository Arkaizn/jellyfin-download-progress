using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>What the placeholder manager should do after a reconcile.</summary>
/// <param name="Create">Items that need a placeholder, with the library placeholder folder to put it in.</param>
/// <param name="Delete">Placeholder folders to remove (item key, folder).</param>
/// <param name="RefreshReal">Imported titles Jellyfin has not shown yet: their folder as Jellyfin sees it.</param>
public sealed record PlaceholderPlan(
    IReadOnlyList<(TrackedItem Item, string LibraryFolder)> Create,
    IReadOnlyList<(string Key, string Folder)> Delete,
    IReadOnlyList<(string Key, string JellyfinPath)> RefreshReal);

/// <summary>Decides placeholders from the cards. Pure, so the rules are unit-tested.</summary>
public static class PlaceholderPlanner
{
    /// <summary>Builds the plan.</summary>
    /// <param name="result">The reconcile result.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="registered">Whether a folder is a path of a Jellyfin library.</param>
    /// <param name="now">Now.</param>
    /// <returns>The plan.</returns>
    public static PlaceholderPlan Plan(ReconcileResult result, PluginConfiguration config, Func<string, bool> registered, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(registered);
        var create = new List<(TrackedItem, string)>();
        var delete = new List<(string, string)>();
        var refresh = new List<(string, string)>();
        var root = config.PlaceholderRoot;
        var grace = TimeSpan.FromSeconds(Math.Max(0, config.GracePeriodSeconds));

        foreach (var removed in result.Removed.Where(m => !string.IsNullOrEmpty(m.PlaceholderPath)))
        {
            delete.Add((removed.Key, removed.PlaceholderPath!));
        }

        foreach (var item in result.Items)
        {
            var wanted = Wanted(item, now, grace);
            if (!wanted && item.PlaceholderPath is { } existing)
            {
                delete.Add((item.Key, existing));
            }
            else if (wanted && item.PlaceholderPath is null && !string.IsNullOrEmpty(root)
                && Mapping(config, item) is { } mapping)
            {
                var folder = PlaceholderPaths.LibraryFolder(root, mapping.LibraryName);
                if (registered(folder))
                {
                    create.Add((item, folder));
                }
            }

            if (AwaitsJellyfin(item) && JellyfinPath(config, item) is { } real)
            {
                refresh.Add((item.Key, real));
            }
        }

        return new PlaceholderPlan(create, delete, refresh);
    }

    /// <summary>Whether the card, or one of its episodes, is imported but not in Jellyfin yet.</summary>
    /// <param name="item">Item.</param>
    /// <returns>True when waiting.</returns>
    public static bool AwaitsJellyfin(TrackedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Step == Step.WaitingForJellyfin || item.Episodes.Any(e => e.Step == Step.WaitingForJellyfin);
    }

    /// <summary>Whether a card should have a placeholder right now.</summary>
    /// <param name="item">Item.</param>
    /// <param name="now">Now.</param>
    /// <param name="grace">Grace period for downloads without a request.</param>
    /// <returns>True when wanted.</returns>
    public static bool Wanted(TrackedItem item, DateTimeOffset now, TimeSpan grace)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.AlreadyInLibrary || item.Step is Step.PendingApproval or Step.WaitingForRelease or Step.Ready || item.Tab == Tab.NotFound)
        {
            return false;
        }

        // A season placeholder goes as soon as the real show is in Jellyfin with any episode of it.
        if (!item.IsMovie && item.Episodes.Any(e => e.Step == Step.Ready))
        {
            return false;
        }

        if (item.ArrOnly)
        {
            // Without a request: only when the download is still running after the grace period.
            return item.PlaceholderPath is not null
                || (item.Step is >= Step.Grabbed and <= Step.Unpacking && now - item.FirstSeen >= grace);
        }

        return true; // approved and released: right away
    }

    /// <summary>Finds the library mapping of a card (a quality-profile rule wins over the plain root folder rule).</summary>
    /// <param name="config">Configuration.</param>
    /// <param name="item">Item.</param>
    /// <returns>The mapping or null.</returns>
    public static LibraryMapping? Mapping(PluginConfiguration config, TrackedItem item)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrEmpty(item.RootFolder))
        {
            return null;
        }

        var source = item.IsMovie ? "radarr" : "sonarr";
        var candidates = config.LibraryMappings
            .Where(m => m.Source == source && SamePath(m.RootFolder, item.RootFolder))
            .ToList();
        return candidates.FirstOrDefault(m => m.QualityProfileId is not null && m.QualityProfileId == item.QualityProfileId)
            ?? candidates.FirstOrDefault(m => m.QualityProfileId is null);
    }

    /// <summary>Translates the arr app's folder of a card to the path Jellyfin sees.</summary>
    /// <param name="config">Configuration.</param>
    /// <param name="item">Item.</param>
    /// <returns>The Jellyfin path or null.</returns>
    public static string? JellyfinPath(PluginConfiguration config, TrackedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var mapping = Mapping(config, item);
        if (mapping is null || string.IsNullOrEmpty(item.ArrPath) || string.IsNullOrEmpty(mapping.JellyfinPath))
        {
            return null;
        }

        var arrRoot = Trim(mapping.RootFolder);
        var arrPath = Trim(item.ArrPath);
        if (!arrPath.StartsWith(arrRoot + "/", StringComparison.Ordinal))
        {
            return null;
        }

        var relative = arrPath[(arrRoot.Length + 1)..];
        if (relative.Split('/').Any(p => p is ".." or "." or ""))
        {
            return null;
        }

        return Path.Combine(mapping.JellyfinPath, relative.Replace('/', Path.DirectorySeparatorChar));
    }

    private static bool SamePath(string? a, string? b) => Trim(a) == Trim(b);

    private static string Trim(string? p) => (p ?? string.Empty).Replace('\\', '/').TrimEnd('/');
}
