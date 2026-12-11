using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>Who gets an alert in Jellyfin (spec: requester and all admins by default).</summary>
public static class Receivers
{
    /// <summary>Jellyfin users to tell.</summary>
    /// <param name="alert">Alert.</param>
    /// <param name="config">Settings.</param>
    /// <param name="admins">Admin user ids.</param>
    /// <returns>User ids.</returns>
    public static IReadOnlySet<Guid> For(Alert alert, PluginConfiguration config, IEnumerable<Guid> admins)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(config);
        var to = new HashSet<Guid>();
        if (alert.AdminOnly)
        {
            to.UnionWith(admins);
            return to;
        }

        var linked = alert.Requesters.Where(r => r.JellyfinUserId is not null).Select(r => r.JellyfinUserId!.Value).ToList();
        if (config.NotifyRequester)
        {
            to.UnionWith(linked);
        }

        // Admins when chosen, and always when no requester can be told (arr-only download, unlinked Seerr user).
        if (config.NotifyAdmins || linked.Count == 0 || !config.NotifyRequester)
        {
            to.UnionWith(admins);
        }

        return to;
    }

    /// <summary>Drops normal users who may not see the title (library access); admins always stay.</summary>
    /// <param name="users">Receivers.</param>
    /// <param name="admins">Admin ids.</param>
    /// <param name="canSee">Whether a user may see the title.</param>
    /// <returns>The receivers allowed to hear about it.</returns>
    public static IReadOnlySet<Guid> OnlyVisible(IReadOnlySet<Guid> users, IEnumerable<Guid> admins, Func<Guid, bool> canSee)
    {
        ArgumentNullException.ThrowIfNull(users);
        ArgumentNullException.ThrowIfNull(canSee);
        var admin = admins.ToHashSet();
        return users.Where(u => admin.Contains(u) || canSee(u)).ToHashSet();
    }
}
