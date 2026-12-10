using System.Diagnostics;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Outcome of one targeted refresh.</summary>
/// <param name="Found">Whether a known parent folder was found.</param>
/// <param name="RefreshedPath">The folder that was validated.</param>
/// <param name="Elapsed">How long it took.</param>
public sealed record RefreshResult(bool Found, string? RefreshedPath, TimeSpan Elapsed);

/// <summary>
/// Refreshes only the folder that changed, in-process, instead of a library scan. Jellyfin's path-based
/// report (<c>/Library/Media/Updated</c>) waits <c>LibraryMonitorDelay</c> (60 s by default); this does not.
/// See docs/research/002-placeholder-spike.md (OQ3).
/// </summary>
public sealed class TargetedRefresh : IDisposable
{
    private readonly ILibraryManager _library;
    private readonly IFileSystem _fileSystem;
    private readonly ILogger<TargetedRefresh> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _pathsChecked;

    /// <summary>
    /// Initializes a new instance of the <see cref="TargetedRefresh"/> class.
    /// </summary>
    /// <param name="library">Library manager.</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="logger">Logger.</param>
    public TargetedRefresh(ILibraryManager library, IFileSystem fileSystem, ILogger<TargetedRefresh> logger)
    {
        _library = library;
        _fileSystem = fileSystem;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Dispose() => _gate.Dispose();

    /// <summary>
    /// Makes Jellyfin notice a created, changed or deleted path. Validates the nearest folder Jellyfin knows
    /// (without descending into its other children); if the path itself became a new folder, validates that
    /// one fully so new seasons and episodes are found too.
    /// </summary>
    /// <param name="path">A path as Jellyfin sees it.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<RefreshResult> RefreshAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var sw = Stopwatch.StartNew();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var target = Path.TrimEndingDirectorySeparator(path);
            if (!_pathsChecked)
            {
                await SyncLibraryPathsAsync(cancellationToken).ConfigureAwait(false);
                _pathsChecked = true;
            }

            var folder = FindNearestFolder(target);
            if (folder is null)
            {
                await SyncLibraryPathsAsync(cancellationToken).ConfigureAwait(false);
                folder = FindNearestFolder(target);
            }

            if (folder is null)
            {
                _logger.LogWarning("No library folder contains {Path}; nothing refreshed", target);
                return new RefreshResult(false, null, sw.Elapsed);
            }

            // The target itself (a title folder): fully, so new episodes in known seasons are found. An ancestor
            // (a library root with thousands of titles): only its own list of children.
            var isTarget = string.Equals(folder.Path, target, StringComparison.Ordinal);
            await folder.ValidateChildren(new Progress<double>(), Options(), recursive: isTarget, allowRemoveRoot: false, cancellationToken)
                .ConfigureAwait(false);

            // The target lay below the known folder: validate the new child on the way to it, fully, so a new
            // series folder brings its seasons and episodes along.
            if (!isTarget)
            {
                var child = ChildOnTheWay(folder.Path, target);
                if (child is not null && _library.FindByPath(child, isFolder: true) is Folder created)
                {
                    await created.ValidateChildren(new Progress<double>(), Options(), recursive: true, allowRemoveRoot: false, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            _logger.LogInformation("Refreshed {Folder} for {Path} in {Ms} ms", folder.Path, target, sw.ElapsedMilliseconds);
            return new RefreshResult(true, folder.Path, sw.Elapsed);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The direct child of <paramref name="parent"/> that leads to <paramref name="target"/>.</summary>
    /// <param name="parent">Known folder.</param>
    /// <param name="target">Target below it.</param>
    /// <returns>The child path or null.</returns>
    internal static string? ChildOnTheWay(string parent, string target)
    {
        var p = Path.TrimEndingDirectorySeparator(parent);
        if (!target.StartsWith(p + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            return null;
        }

        var rest = target[(p.Length + 1)..];
        var cut = rest.IndexOf(Path.DirectorySeparatorChar, StringComparison.Ordinal);
        return Path.Combine(p, cut < 0 ? rest : rest[..cut]);
    }

    /// <summary>
    /// Makes Jellyfin take in library paths that were added without a scan: a library re-reads its list of paths
    /// only when its own metadata is refreshed, and until then items in a new path belong to no library (they
    /// exist but no user sees them). Touches only the library folders themselves, a handful of items.
    /// </summary>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>A task.</returns>
    public async Task SyncLibraryPathsAsync(CancellationToken cancellationToken)
    {
        var root = _library.RootFolder;
        await root.ValidateChildren(new Progress<double>(), Options(), recursive: false, allowRemoveRoot: false, cancellationToken)
            .ConfigureAwait(false);
        foreach (var library in _library.GetUserRootFolder().Children.OfType<CollectionFolder>().ToList())
        {
            if (library.RequiresRefresh())
            {
                await library.RefreshMetadata(Options(), cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Library {Library} took in its new paths", library.Name);
            }
        }
    }

    private MetadataRefreshOptions Options() => new(new DirectoryService(_fileSystem))
    {
        MetadataRefreshMode = MetadataRefreshMode.Default,
        ImageRefreshMode = MetadataRefreshMode.Default,
    };

    private Folder? FindNearestFolder(string path)
    {
        var current = path;
        while (!string.IsNullOrEmpty(current))
        {
            if (_library.FindByPath(current, isFolder: true) is Folder folder)
            {
                return folder;
            }

            current = Path.GetDirectoryName(current);
        }

        return null;
    }
}
