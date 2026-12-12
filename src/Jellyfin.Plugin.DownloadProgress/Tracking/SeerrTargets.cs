using System.Globalization;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>One folder a request can be approved into.</summary>
/// <param name="Name">Short name (the last part of the path).</param>
/// <param name="Path">Root folder path as Radarr/Sonarr knows it.</param>
/// <param name="ProfileId">The folder's default quality profile.</param>
/// <param name="ProfileName">Its name.</param>
/// <param name="Suggested">Whether Seerr would pick this folder for the request.</param>
public sealed record ApproveFolder(string Name, string Path, int ProfileId, string? ProfileName, bool Suggested);

/// <summary>A quality profile of the server.</summary>
/// <param name="Id">Radarr/Sonarr id of the profile.</param>
/// <param name="Name">Its name.</param>
public sealed record ApproveProfile(int Id, string Name);

/// <summary>Where Seerr can send a request of one kind: its default (non-4K) Radarr or Sonarr server, that server's root folders and its quality profiles.</summary>
/// <param name="ServerId">Seerr's id of the server.</param>
/// <param name="Folders">Root folders.</param>
/// <param name="Profiles">Every quality profile of the server (any of them can be picked in the dialog).</param>
public sealed record ApproveTargets(int ServerId, IReadOnlyList<ApproveFolder> Folders, IReadOnlyList<ApproveProfile> Profiles);

/// <summary>What a request is sent with: Seerr's server, the root folder and the quality profile.</summary>
/// <param name="ServerId">Seerr's id of the server.</param>
/// <param name="Folder">Root folder path.</param>
/// <param name="ProfileId">Quality profile id.</param>
public sealed record ApproveChoice(int ServerId, string Folder, int ProfileId);

/// <summary>
/// Reads Seerr's targets for a request (decision 9 and 26): the root folders of its default non-4K server; the
/// suggestion is the folder the request already names, else Seerr's anime folder for anime, else its default folder.
/// A folder's profile is Seerr's anime profile for the anime folder and the server's default profile for every
/// other folder (neither Seerr nor Radarr/Sonarr keep a profile per folder).
/// </summary>
public sealed class SeerrTargets
{
    // TMDB keyword Seerr uses to treat a show as anime.
    private const int AnimeKeyword = 210024;

    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="SeerrTargets"/> class.
    /// </summary>
    /// <param name="http">HTTP layer.</param>
    public SeerrTargets(ServiceHttp http) => _http = http;

    /// <summary>Reads the targets for a card.</summary>
    /// <param name="item">The card (film or season, with its Seerr request ids).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The targets, or null when Seerr has no server for the kind.</returns>
    public async Task<ApproveTargets?> GetAsync(TrackedItem item, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = item.IsMovie ? "radarr" : "sonarr";
        using var servers = await _http.GetJsonAsync(ServiceKind.Seerr, $"/api/v1/service/{kind}", null, cancellationToken).ConfigureAwait(false);
        if (servers.RootElement.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var normal = servers.RootElement.EnumerateArray().Where(s => !Bool(s, "is4k")).ToList();
        var server = normal.FirstOrDefault(s => Bool(s, "isDefault"));
        if (server.ValueKind != JsonValueKind.Object)
        {
            server = normal.FirstOrDefault();
        }

        if (server.ValueKind != JsonValueKind.Object || Int(server, "id") is not int serverId)
        {
            return null;
        }

        using var details = await _http.GetJsonAsync(ServiceKind.Seerr, string.Create(CultureInfo.InvariantCulture, $"/api/v1/service/{kind}/{serverId}"), null, cancellationToken).ConfigureAwait(false);
        var root = details.RootElement;
        var s = root.TryGetProperty("server", out var sv) && sv.ValueKind == JsonValueKind.Object ? sv : server;
        var defaultDir = Str(s, "activeDirectory");
        var defaultProfile = Int(s, "activeProfileId") ?? 0;
        var animeDir = Str(s, "activeAnimeDirectory");
        var animeProfile = Int(s, "activeAnimeProfileId") ?? defaultProfile;
        var profiles = root.TryGetProperty("profiles", out var p) && p.ValueKind == JsonValueKind.Array
            ? p.EnumerateArray().Where(x => Int(x, "id") is not null).GroupBy(x => Int(x, "id")!.Value).ToDictionary(g => g.Key, g => Str(g.First(), "name"))
            : [];

        var asked = await RequestedFolderAsync(item, cancellationToken).ConfigureAwait(false);
        var anime = !string.IsNullOrEmpty(animeDir) && (item.IsAnime || await IsAnimeAsync(item, cancellationToken).ConfigureAwait(false));
        var suggestion = asked ?? (anime ? animeDir : defaultDir);

        var folders = new List<ApproveFolder>();
        if (root.TryGetProperty("rootFolders", out var rf) && rf.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in rf.EnumerateArray())
            {
                if (Str(f, "path") is not { Length: > 0 } path)
                {
                    continue;
                }

                var profile = Same(path, animeDir) ? animeProfile : defaultProfile;
                folders.Add(new ApproveFolder(NameOf(path), path, profile, profiles.GetValueOrDefault(profile), Same(path, suggestion)));
            }
        }

        if (folders.Count > 0 && !folders.Any(f => f.Suggested))
        {
            folders[0] = folders[0] with { Suggested = true };
        }

        var list = profiles.Select(x => new ApproveProfile(x.Key, x.Value ?? x.Key.ToString(CultureInfo.InvariantCulture))).ToList();
        return new ApproveTargets(serverId, folders, list);
    }

    /// <summary>
    /// Checks a folder (and optional profile) picked in the dialog against the current targets. Without a profile the
    /// folder's default profile goes along (decision 26).
    /// </summary>
    /// <param name="targets">Current targets (null: Seerr has no server).</param>
    /// <param name="rootFolder">Chosen folder path.</param>
    /// <param name="profileId">Chosen profile, or null for the folder's default.</param>
    /// <returns>The choice, or the error to show.</returns>
    public static (ApproveChoice? Choice, string? Error) Choose(ApproveTargets? targets, string rootFolder, int? profileId)
    {
        var folder = targets?.Folders.FirstOrDefault(f => string.Equals(f.Path, rootFolder, StringComparison.Ordinal));
        if (targets is null || folder is null)
        {
            return (null, "That folder is no longer offered by Seerr. Open the dialog again.");
        }

        var profile = profileId ?? folder.ProfileId;
        return targets.Profiles.Any(p => p.Id == profile) || (profileId is null && targets.Profiles.Count == 0)
            ? (new ApproveChoice(targets.ServerId, folder.Path, profile), null)
            : (null, "That quality profile is no longer offered by Seerr. Open the dialog again.");
    }

    /// <summary>The last part of a folder path ("/media/anime-shows" → "anime-shows").</summary>
    /// <param name="path">Path.</param>
    /// <returns>Name.</returns>
    internal static string NameOf(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return cut >= 0 && cut < trimmed.Length - 1 ? trimmed[(cut + 1)..] : trimmed;
    }

    private static bool Same(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.TrimEnd('/', '\\'), b.TrimEnd('/', '\\'), StringComparison.Ordinal);

    // An advanced request can already name its folder; that is Seerr's choice for it.
    private async Task<string?> RequestedFolderAsync(TrackedItem item, CancellationToken ct)
    {
        if (item.SeerrRequestIds.Count == 0)
        {
            return null;
        }

        using var req = await _http.GetJsonAsync(ServiceKind.Seerr, string.Create(CultureInfo.InvariantCulture, $"/api/v1/request/{item.SeerrRequestIds[0]}"), null, ct).ConfigureAwait(false);
        return Str(req.RootElement, "rootFolder") is { Length: > 0 } folder ? folder : null;
    }

    private async Task<bool> IsAnimeAsync(TrackedItem item, CancellationToken ct)
    {
        if (item.IsMovie || item.TmdbId is not int tmdb)
        {
            return false;
        }

        using var tv = await _http.GetJsonAsync(ServiceKind.Seerr, string.Create(CultureInfo.InvariantCulture, $"/api/v1/tv/{tmdb}"), null, ct).ConfigureAwait(false);
        return tv.RootElement.TryGetProperty("keywords", out var k) && k.ValueKind == JsonValueKind.Array
            && k.EnumerateArray().Any(x => Int(x, "id") == AnimeKeyword);
    }

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int? Int(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
