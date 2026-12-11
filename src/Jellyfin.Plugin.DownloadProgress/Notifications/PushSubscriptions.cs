using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>One browser that opted in to push.</summary>
/// <param name="UserId">Jellyfin user.</param>
/// <param name="Endpoint">Push service URL (a capability: never logged or sent back).</param>
/// <param name="P256dh">Browser key, base64url.</param>
/// <param name="Auth">Auth secret, base64url.</param>
/// <param name="Created">When.</param>
public sealed record PushSubscription(Guid UserId, string Endpoint, string P256dh, string Auth, DateTimeOffset Created);

/// <summary>Push subscriptions, in a file next to the plugin state.</summary>
public sealed class PushSubscriptions
{
    /// <summary>Most browsers one user may register.</summary>
    public const int MaxPerUser = 10;

    private readonly string? _path;
    private readonly ILogger<PushSubscriptions> _logger;
    private readonly Lock _lock = new();
    private List<PushSubscription> _all = [];

    /// <summary>Initializes a new instance of the <see cref="PushSubscriptions"/> class.</summary>
    /// <param name="paths">Paths.</param>
    /// <param name="logger">Logger.</param>
    public PushSubscriptions(IApplicationPaths paths, ILogger<PushSubscriptions> logger)
        : this(Path.Combine(paths.PluginConfigurationsPath, "DownloadProgress", "push-subscriptions.json"), logger)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PushSubscriptions"/> class (tests: null path).</summary>
    /// <param name="path">File, or null.</param>
    /// <param name="logger">Logger.</param>
    public PushSubscriptions(string? path, ILogger<PushSubscriptions> logger)
    {
        _path = path;
        _logger = logger;
        if (path is not null && File.Exists(path))
        {
            try
            {
                _all = JsonSerializer.Deserialize<List<PushSubscription>>(File.ReadAllText(path)) ?? [];
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Push subscriptions could not be read ({Error})", ex.GetType().Name);
            }
        }
    }

    /// <summary>Adds or refreshes a browser; the oldest of the user's browsers goes past the limit.</summary>
    /// <param name="sub">Subscription.</param>
    public void Add(PushSubscription sub)
    {
        ArgumentNullException.ThrowIfNull(sub);
        lock (_lock)
        {
            var mine = _all.Where(x => x.UserId == sub.UserId && x.Endpoint != sub.Endpoint).OrderByDescending(x => x.Created).Take(MaxPerUser - 1);
            _all = [.. _all.Where(x => x.UserId != sub.UserId && x.Endpoint != sub.Endpoint), .. mine, sub];
            Save();
        }
    }

    /// <summary>Removes a browser of a user.</summary>
    /// <param name="userId">User.</param>
    /// <param name="endpoint">Endpoint.</param>
    /// <returns>True when it was there.</returns>
    public bool Remove(Guid userId, string endpoint)
    {
        lock (_lock)
        {
            var n = _all.RemoveAll(x => x.UserId == userId && x.Endpoint == endpoint);
            if (n > 0)
            {
                Save();
            }

            return n > 0;
        }
    }

    /// <summary>Removes a browser the push service no longer knows.</summary>
    /// <param name="endpoint">Endpoint.</param>
    public void Forget(string endpoint)
    {
        lock (_lock)
        {
            if (_all.RemoveAll(x => x.Endpoint == endpoint) > 0)
            {
                Save();
            }
        }
    }

    /// <summary>Whether a user has this browser registered.</summary>
    /// <param name="userId">User.</param>
    /// <param name="endpoint">Endpoint.</param>
    /// <returns>True when registered.</returns>
    public bool Has(Guid userId, string endpoint)
    {
        lock (_lock)
        {
            return _all.Any(x => x.UserId == userId && x.Endpoint == endpoint);
        }
    }

    /// <summary>Browsers of some users.</summary>
    /// <param name="users">Users.</param>
    /// <returns>Subscriptions.</returns>
    public IReadOnlyList<PushSubscription> For(IReadOnlySet<Guid> users)
    {
        lock (_lock)
        {
            return _all.Where(x => users.Contains(x.UserId)).ToList();
        }
    }

    private void Save()
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_all));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Push subscriptions could not be saved ({Error})", ex.GetType().Name);
        }
    }
}
