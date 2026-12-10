using System.Reflection;
using System.Xml;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Result of a placeholder delete.</summary>
/// <param name="Deleted">Whether the folder is gone.</param>
/// <param name="Unknown">Entries the plugin did not write (left alone, reported to admins).</param>
public sealed record DeleteResult(bool Deleted, IReadOnlyList<string> Unknown);

/// <summary>
/// Writes and deletes placeholder folders. Placeholders carry title, year, plot and poster but no provider ids
/// and locked metadata, so neither Jellyfin nor Seerr takes them for the real title (docs/research/002).
/// </summary>
public sealed class PlaceholderWriter
{
    /// <summary>Name of the HTTP client for TMDB posters (no redirects, fixed host).</summary>
    public const string PosterClientName = "DownloadProgress.Posters";

    private const string PosterFile = "poster.jpg";
    private const string ShowNfo = "tvshow.nfo";
    private const long MaxPosterBytes = 5 * 1024 * 1024;
    private const string ClipResource = "Jellyfin.Plugin.DownloadProgress.Assets.not-ready.mp4";

    private readonly PlaceholderMarker _marker;
    private readonly IHttpClientFactory _http;
    private readonly ILogger<PlaceholderWriter> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaceholderWriter"/> class.
    /// </summary>
    /// <param name="marker">Marker.</param>
    /// <param name="http">HTTP client factory.</param>
    /// <param name="logger">Logger.</param>
    public PlaceholderWriter(PlaceholderMarker marker, IHttpClientFactory http, ILogger<PlaceholderWriter> logger)
    {
        _marker = marker;
        _http = http;
        _logger = logger;
    }

    /// <summary>Gets the folder a film's placeholder goes to.</summary>
    /// <param name="libraryFolder">The library's placeholder folder.</param>
    /// <param name="item">Item.</param>
    /// <returns>The folder.</returns>
    public static string MovieFolder(string libraryFolder, TrackedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Path.Combine(libraryFolder, PlaceholderLayout.TitleFolder(item.Title, item.Year));
    }

    /// <summary>Gets the season folder a season's placeholder goes to.</summary>
    /// <param name="libraryFolder">The library's placeholder folder.</param>
    /// <param name="item">Item.</param>
    /// <returns>The folder.</returns>
    public static string SeasonFolder(string libraryFolder, TrackedItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Path.Combine(libraryFolder, PlaceholderLayout.TitleFolder(item.Title, item.Year), PlaceholderLayout.SeasonFolder(item.SeasonNumber ?? 1));
    }

    /// <summary>Writes a film or season placeholder, unless a verified one is there already.</summary>
    /// <param name="root">Placeholder root.</param>
    /// <param name="libraryFolder">The library's placeholder folder.</param>
    /// <param name="item">Item.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The placeholder folder (season folder for shows), or null when the target is taken by something else.</returns>
    public async Task<string?> WriteAsync(string root, string libraryFolder, TrackedItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.IsMovie)
        {
            var folder = MovieFolder(libraryFolder, item);
            if (!PrepareFolder(root, folder, item.Key))
            {
                return null;
            }

            var name = Path.GetFileName(folder);
            await WriteClipAsync(Path.Combine(folder, name + PlaceholderLayout.ClipExtension), cancellationToken).ConfigureAwait(false);
            WriteNfo(Path.Combine(folder, name + ".nfo"), "movie", item.Title, item.Year, item.Overview, null);
            await WritePosterAsync(item.PosterPath, Path.Combine(folder, PosterFile), cancellationToken).ConfigureAwait(false);
            _marker.Write(root, folder, item.Key);
            return folder;
        }

        var season = SeasonFolder(libraryFolder, item);
        var series = Path.GetDirectoryName(season)!;
        var seriesKey = ItemKeys.Series(item.TvdbId ?? 0);
        if (!PrepareFolder(root, series, seriesKey) || !PrepareFolder(root, season, item.Key))
        {
            return null;
        }

        WriteNfo(Path.Combine(series, ShowNfo), "tvshow", item.Title, item.Year, item.Overview, null);
        await WritePosterAsync(item.PosterPath, Path.Combine(series, PosterFile), cancellationToken).ConfigureAwait(false);
        _marker.Write(root, series, seriesKey);

        var ep = PlaceholderLayout.EpisodeBase(Path.GetFileName(series), item.SeasonNumber ?? 1);
        await WriteClipAsync(Path.Combine(season, ep + PlaceholderLayout.ClipExtension), cancellationToken).ConfigureAwait(false);
        WriteNfo(Path.Combine(season, ep + ".nfo"), "episodedetails", "Not ready yet", null, null, (item.SeasonNumber ?? 1, 1));
        _marker.Write(root, season, item.Key);
        return season;
    }

    /// <summary>
    /// Deletes a placeholder folder: only when its marker verifies, only the files the plugin writes. A season folder
    /// also takes its series folder when no other season is left.
    /// </summary>
    /// <param name="root">Placeholder root.</param>
    /// <param name="folder">Folder.</param>
    /// <returns>The result.</returns>
    public DeleteResult Delete(string root, string folder)
    {
        if (!LibraryIndex.IsUnder(folder, root) || Path.GetFullPath(folder) == Path.GetFullPath(root))
        {
            return new DeleteResult(false, [folder]);
        }

        if (!Directory.Exists(folder))
        {
            return new DeleteResult(true, []);
        }

        var key = _marker.Verify(root, folder);
        if (key is null)
        {
            _logger.LogWarning("Not deleting {Folder}: it has no valid placeholder marker", folder);
            return new DeleteResult(false, [folder]);
        }

        var result = DeleteKnown(folder, key.StartsWith("tv:", StringComparison.Ordinal) && key.Contains(":s", StringComparison.Ordinal));
        if (result.Deleted && Path.GetFileName(folder).StartsWith("Season ", StringComparison.Ordinal))
        {
            var series = Path.GetDirectoryName(folder)!;
            if (Directory.Exists(series) && !Directory.EnumerateDirectories(series).Any() && _marker.Verify(root, series) is not null)
            {
                var s = DeleteKnown(series, isSeason: false);
                return new DeleteResult(true, s.Unknown);
            }
        }

        return result;
    }

    private DeleteResult DeleteKnown(string folder, bool isSeason)
    {
        var unknown = new List<string>();
        foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
        {
            var known = entry is FileInfo && entry.LinkTarget is null && IsKnownFile(entry.Name, isSeason);
            if (!known)
            {
                unknown.Add(entry.FullName);
            }
        }

        foreach (var entry in new DirectoryInfo(folder).EnumerateFiles())
        {
            if (entry.Name != PlaceholderMarker.FileName && !unknown.Contains(entry.FullName))
            {
                entry.Delete();
            }
        }

        if (unknown.Count > 0)
        {
            _logger.LogWarning("Placeholder {Folder} holds {Count} file(s) the plugin did not write; left in place", folder, unknown.Count);
            return new DeleteResult(false, unknown);
        }

        File.Delete(Path.Combine(folder, PlaceholderMarker.FileName));
        Directory.Delete(folder);
        return new DeleteResult(true, []);
    }

    private static bool IsKnownFile(string name, bool isSeason)
    {
        if (name == PlaceholderMarker.FileName)
        {
            return true;
        }

        if (isSeason)
        {
            return name.EndsWith(PlaceholderLayout.ClipExtension, StringComparison.Ordinal) || name.EndsWith(".nfo", StringComparison.Ordinal);
        }

        return name is PosterFile or ShowNfo
            || name.EndsWith(PlaceholderLayout.ClipExtension, StringComparison.Ordinal)
            || name.EndsWith(".nfo", StringComparison.Ordinal);
    }

    // Creates the folder, or accepts it when it is our own placeholder for the same key.
    private bool PrepareFolder(string root, string folder, string key)
    {
        if (!LibraryIndex.IsUnder(folder, root))
        {
            return false;
        }

        if (Directory.Exists(folder))
        {
            var existing = _marker.Verify(root, folder);
            if (existing != key && Directory.EnumerateFileSystemEntries(folder).Any())
            {
                _logger.LogWarning("Placeholder target {Folder} is in use by something else; skipped", folder);
                return false;
            }
        }

        Directory.CreateDirectory(folder);
        return true;
    }

    private static async Task WriteClipAsync(string path, CancellationToken ct)
    {
        if (File.Exists(path))
        {
            return;
        }

        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ClipResource)
            ?? throw new InvalidOperationException("embedded clip missing");
        await using (stream.ConfigureAwait(false))
        {
            var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await using (fs.ConfigureAwait(false))
            {
                await stream.CopyToAsync(fs, ct).ConfigureAwait(false);
            }
        }
    }

    private static void WriteNfo(string path, string root, string title, int? year, string? plot, (int Season, int Episode)? episode)
    {
        var settings = new XmlWriterSettings { Indent = true, Encoding = new System.Text.UTF8Encoding(false) };
        using var w = XmlWriter.Create(path, settings);
        w.WriteStartDocument(true);
        w.WriteStartElement(root);
        w.WriteElementString("title", title);
        if (year is int y)
        {
            w.WriteElementString("year", y.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(plot))
        {
            w.WriteElementString("plot", plot);
        }

        if (episode is var (season, number))
        {
            w.WriteElementString("season", season.ToString(System.Globalization.CultureInfo.InvariantCulture));
            w.WriteElementString("episode", number.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        w.WriteElementString("lockdata", "true"); // no provider ids, metadata locked: see docs/research/002
        w.WriteEndElement();
        w.WriteEndDocument();
    }

    private async Task WritePosterAsync(string? posterPath, string dest, CancellationToken ct)
    {
        var url = Projection.PosterUrl(posterPath);
        if (url is null || File.Exists(dest))
        {
            return;
        }

        try
        {
            using var client = _http.CreateClient(PosterClientName);
            using var res = await client.GetAsync(new Uri(url.Replace("/w342/", "/w500/", StringComparison.Ordinal)), HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > MaxPosterBytes
                || res.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp"))
            {
                return;
            }

            var tmp = dest + ".tmp";
            var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write);
            await using (fs.ConfigureAwait(false))
            {
                var body = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                await using (body.ConfigureAwait(false))
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int n;
                    while ((n = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                    {
                        total += n;
                        if (total > MaxPosterBytes)
                        {
                            return;
                        }

                        await fs.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                    }
                }
            }

            File.Move(tmp, dest, overwrite: true);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            _logger.LogInformation("Poster for a placeholder not fetched: {Reason}", ex.GetType().Name);
        }
        finally
        {
            if (File.Exists(dest + ".tmp"))
            {
                File.Delete(dest + ".tmp");
            }
        }
    }
}
