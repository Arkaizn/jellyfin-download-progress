using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>What the placeholder manager should do after a reconcile.</summary>
/// <param name="Create">Items that need a placeholder, with the library placeholder folder to put it in.</param>
/// <param name="Delete">Placeholder folders to remove (item key, folder).</param>
/// <param name="RefreshReal">
/// Imported titles Jellyfin has not shown yet: their folder as Jellyfin sees it, or, when it cannot be worked out,
/// why not (the folder is then null).
/// </param>
public sealed record PlaceholderPlan(
    IReadOnlyList<(TrackedItem Item, string LibraryFolder)> Create,
    IReadOnlyList<(string Key, string Folder)> Delete,
    IReadOnlyList<ScanTarget> RefreshReal);

/// <summary>An imported title to bring into Jellyfin.</summary>
/// <param name="Key">Card key.</param>
/// <param name="JellyfinPath">Its folder as Jellyfin sees it, or null.</param>
/// <param name="Problem">Why there is no folder, when there is none.</param>
/// <param name="IsMovie">Film or series.</param>
/// <param name="TmdbId">The film's TMDB id.</param>
/// <param name="TvdbId">The series' TVDB id.</param>
public sealed record ScanTarget(string Key, string? JellyfinPath, string? Problem, bool IsMovie = true, int? TmdbId = null, int? TvdbId = null);

/// <summary>Decides placeholders from the cards. Pure, so the rules are unit-tested.</summary>
public static class PlaceholderPlanner
{
    /// <summary>Builds the plan.</summary>
    /// <param name="result">The reconcile result.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="registered">Whether a folder is a path of a Jellyfin library.</param>
    /// <param name="now">Now.</param>
    /// <param name="libraryFolders">The folders of all Jellyfin libraries, to find a title's folder without a mapping.</param>
    /// <returns>The plan.</returns>
    public static PlaceholderPlan Plan(ReconcileResult result, PluginConfiguration config, Func<string, bool> registered, DateTimeOffset now,
        IReadOnlyCollection<string>? libraryFolders = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(registered);
        var create = new List<(TrackedItem, string)>();
        var delete = new List<(string, string)>();
        var refresh = new List<ScanTarget>();
        var root = config.PlaceholderRoot;
        var placeholderRoot = Trim(root);
        var realFolders = (libraryFolders ?? [])
            .Where(f => placeholderRoot.Length == 0 || (Trim(f) != placeholderRoot && !Trim(f).StartsWith(placeholderRoot + "/", StringComparison.Ordinal)))
            .ToList();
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

            if (AwaitsJellyfin(item))
            {
                var real = JellyfinPath(config, item) ?? InferredPath(item, realFolders);
                refresh.Add(new ScanTarget(item.Key, real, real is not null ? null
                    : string.IsNullOrEmpty(item.ArrPath)
                        ? "Radarr/Sonarr did not say where the files are."
                        : $"No Jellyfin library folder matches {item.RootFolder ?? Path.GetDirectoryName(item.ArrPath)}. Add a library mapping in the settings.",
                    item.IsMovie, item.TmdbId, item.TvdbId));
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

    /// <summary>
    /// Without a mapping: the library folder whose last folder names match the end of the arr app's root folder
    /// (Sonarr's /mnt/media/series and Jellyfin's /media/series share "media/series"), with the title's folder below it.
    /// The match with most shared names wins; a tie between different folders gives no answer.
    /// </summary>
    /// <param name="item">Item.</param>
    /// <param name="libraryFolders">Folders of all Jellyfin libraries.</param>
    /// <returns>The Jellyfin path or null.</returns>
    public static string? InferredPath(TrackedItem item, IReadOnlyCollection<string> libraryFolders)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(libraryFolders);
        var arrPath = Trim(item.ArrPath);
        var arrRoot = Trim(string.IsNullOrEmpty(item.RootFolder) ? Path.GetDirectoryName(arrPath) : item.RootFolder);
        if (arrRoot.Length == 0 || !arrPath.StartsWith(arrRoot + "/", StringComparison.Ordinal))
        {
            return null;
        }

        var relative = arrPath[(arrRoot.Length + 1)..];
        if (relative.Split('/').Any(p => p is ".." or "." or ""))
        {
            return null;
        }

        var rootParts = arrRoot.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var best = libraryFolders
            .Select(f => (Folder: Trim(f), Shared: SharedTail(rootParts, Trim(f).Split('/', StringSplitOptions.RemoveEmptyEntries))))
            .Where(x => x.Shared > 0)
            .GroupBy(x => x.Shared)
            .OrderByDescending(g => g.Key)
            .FirstOrDefault()?
            .Select(x => x.Folder)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return best is { Count: 1 } ? Path.Combine(best[0], relative.Replace('/', Path.DirectorySeparatorChar)) : null;
    }

    private static int SharedTail(string[] a, string[] b)
    {
        var n = 0;
        while (n < a.Length && n < b.Length && string.Equals(a[a.Length - 1 - n], b[b.Length - 1 - n], StringComparison.Ordinal))
        {
            n++;
        }

        return n;
    }

    private static bool SamePath(string? a, string? b) => Trim(a) == Trim(b);

    private static string Trim(string? p) => (p ?? string.Empty).Replace('\\', '/').TrimEnd('/');
}
