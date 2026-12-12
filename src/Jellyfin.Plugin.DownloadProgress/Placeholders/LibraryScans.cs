using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>One Jellyfin library and its scan.</summary>
/// <param name="Id">The library's item id.</param>
/// <param name="Name">Library name.</param>
/// <param name="Scanning">Whether Jellyfin is scanning it or has it queued.</param>
/// <param name="Percent">Jellyfin's own progress, 0-100, when it reports one.</param>
/// <param name="Since">When the scan started (as far as the plugin saw it).</param>
public sealed record LibraryScan(Guid Id, string Name, bool Scanning, double? Percent, DateTimeOffset? Since);

/// <summary>A library as Jellyfin reports it.</summary>
/// <param name="Id">Item id.</param>
/// <param name="Name">Name.</param>
/// <param name="Status">"Active", "Queued" or "Idle".</param>
/// <param name="Progress">Progress 0-100 while active.</param>
public sealed record LibraryState(Guid Id, string Name, string? Status, double? Progress);

/// <summary>
/// "Scan library" on the Downloads page: refreshes whole libraries the way Jellyfin's own "Scan library" does
/// (one refresh per library, so each reports its own percent in <c>/Library/VirtualFolders</c>).
/// </summary>
public sealed class LibraryScans
{
    private static readonly TimeSpan StartGrace = TimeSpan.FromSeconds(5);
    private readonly ILibraryManager _library;
    private readonly IProviderManager _providers;
    private readonly IFileSystem _fileSystem;
    private readonly TimeProvider _time;
    private readonly ILogger<LibraryScans> _logger;
    private readonly Dictionary<Guid, DateTimeOffset> _since = [];
    private readonly Lock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="LibraryScans"/> class.
    /// </summary>
    /// <param name="library">Library manager.</param>
    /// <param name="providers">Provider manager (refresh queue).</param>
    /// <param name="fileSystem">File system.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public LibraryScans(ILibraryManager library, IProviderManager providers, IFileSystem fileSystem, TimeProvider time, ILogger<LibraryScans> logger)
    {
        _library = library;
        _providers = providers;
        _fileSystem = fileSystem;
        _time = time;
        _logger = logger;
    }

    /// <summary>Every library with its scan state.</summary>
    /// <returns>The libraries in Jellyfin's order.</returns>
    public IReadOnlyList<LibraryScan> Current()
    {
        var states = Read();
        lock (_lock)
        {
            return Project(states, _since, _time.GetUtcNow());
        }
    }

    /// <summary>Starts a scan of one library, or of every library (<paramref name="id"/> null). A library already scanning is left alone.</summary>
    /// <param name="id">Library id, or null for all.</param>
    /// <returns>The libraries after starting.</returns>
    public IReadOnlyList<LibraryScan> Start(Guid? id)
    {
        var now = _time.GetUtcNow();
        foreach (var lib in Read().Where(l => id is null || l.Id == id))
        {
            if (IsScanning(lib.Status))
            {
                continue;
            }

            _providers.QueueRefresh(
                lib.Id,
                new MetadataRefreshOptions(new DirectoryService(_fileSystem))
                {
                    MetadataRefreshMode = MetadataRefreshMode.Default,
                    ImageRefreshMode = MetadataRefreshMode.Default,
                    ReplaceAllMetadata = false,
                    ReplaceAllImages = false,
                },
                RefreshPriority.High);
            lock (_lock)
            {
                _since[lib.Id] = now;
            }

            _logger.LogInformation("Library scan of {Library} started from the Downloads page", lib.Name);
        }

        return Current();
    }

    /// <summary>
    /// The scan state of each library. A library started here counts as scanning for a few seconds even before
    /// Jellyfin reports it; its start time is forgotten once it is idle again.
    /// </summary>
    /// <param name="states">Libraries as Jellyfin reports them.</param>
    /// <param name="since">Start times, updated in place.</param>
    /// <param name="now">Now.</param>
    /// <returns>The scans.</returns>
    internal static IReadOnlyList<LibraryScan> Project(IReadOnlyList<LibraryState> states, IDictionary<Guid, DateTimeOffset> since, DateTimeOffset now)
    {
        var result = new List<LibraryScan>();
        foreach (var s in states)
        {
            var busy = IsScanning(s.Status);
            if (busy)
            {
                since.TryAdd(s.Id, now);
            }
            else if (since.TryGetValue(s.Id, out var started) && now - started < StartGrace)
            {
                busy = true; // started here, Jellyfin does not report it yet
            }
            else
            {
                since.Remove(s.Id);
            }

            result.Add(new LibraryScan(s.Id, s.Name, busy, busy ? s.Progress : null, busy && since.TryGetValue(s.Id, out var at) ? at : null));
        }

        return result;
    }

    private static bool IsScanning(string? status) => status is "Active" or "Queued";

    private List<LibraryState> Read() => _library.GetVirtualFolders(true)
        .Where(v => Guid.TryParse(v.ItemId, out _))
        .Select(v => new LibraryState(Guid.Parse(v.ItemId), v.Name, v.RefreshStatus, v.RefreshProgress))
        .ToList();
}
