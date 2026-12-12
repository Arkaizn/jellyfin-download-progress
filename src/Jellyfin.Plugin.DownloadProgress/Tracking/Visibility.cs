using System;
using System.Collections.Generic;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Placeholders;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>What one Jellyfin user may see.</summary>
/// <param name="AllLibraries">The user has access to every library.</param>
/// <param name="Libraries">Names of the libraries the user has access to (when not all).</param>
/// <param name="ItemVisible">Jellyfin's own check for an item id: true or false, or null when Jellyfin does not know the id.</param>
/// <param name="UserId">The user (to know their own requests).</param>
public sealed record UserAccess(bool AllLibraries, IReadOnlySet<string> Libraries, Func<Guid, bool?> ItemVisible, Guid UserId = default)
{
    /// <summary>Gets access to nothing (unknown user).</summary>
    public static UserAccess Nothing { get; } = new(false, new HashSet<string>(), _ => false);
}

/// <summary>How a normal user sees a title.</summary>
public enum Sight
{
    /// <summary>Not at all.</summary>
    Hidden,

    /// <summary>As usual.</summary>
    Shown,

    /// <summary>Their own request went into a library they cannot open: the card stays, without any Jellyfin link, with a note.</summary>
    NoAccess,
}

/// <summary>
/// Whether a user may see a title: a normal user sees only titles of libraries their account can open, in every
/// view and alert (spec: library access, decision 45). While the library cannot be told yet (pending request, no
/// Radarr/Sonarr entry, no mapping), only the title's requesters see it: it is their own request. A requester whose
/// request went into a library they cannot open keeps the card as <see cref="Sight.NoAccess"/>. Admins are not filtered.
/// </summary>
public static class Visibility
{
    /// <summary>Decides for one card.</summary>
    /// <param name="item">The card.</param>
    /// <param name="access">The user's access.</param>
    /// <param name="config">Settings, for the library mapping of titles not in Jellyfin yet.</param>
    /// <returns>True when the user may see it as usual (counters, alerts, the home row's links).</returns>
    public static bool CanSee(TrackedItem item, UserAccess access, PluginConfiguration config) => See(item, access, config) == Sight.Shown;

    /// <summary>Decides for one card, with the requester's own card in a closed library (decision 45).</summary>
    /// <param name="item">The card.</param>
    /// <param name="access">The user's access.</param>
    /// <param name="config">Settings, for the library mapping of titles not in Jellyfin yet.</param>
    /// <returns>How the user sees it.</returns>
    public static Sight See(TrackedItem item, UserAccess access, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(config);

        // Titles Jellyfin already has (the real item, a placeholder, the item an upgrade replaces, or the film or
        // series a new season or request belongs to): Jellyfin decides.
        var known = false;
        foreach (var id in Ids(item))
        {
            switch (access.ItemVisible(id))
            {
                case true: return Sight.Shown;
                case false: known = true; break;
            }
        }

        var own = access.UserId != Guid.Empty && item.Requesters.Any(r => r.JellyfinUserId == access.UserId);
        var closed = own ? Sight.NoAccess : Sight.Hidden;
        if (known)
        {
            return closed;
        }

        if (access.AllLibraries)
        {
            return Sight.Shown;
        }

        // Not in Jellyfin yet: the library the title will go to, by the library mapping.
        var library = PlaceholderPlanner.Mapping(config, item)?.LibraryName;
        if (!string.IsNullOrEmpty(library))
        {
            return access.Libraries.Contains(library) ? Sight.Shown : closed;
        }

        // Library not known yet: the requester's own request shows (nothing they do not know already), others not.
        return own ? Sight.Shown : Sight.Hidden;
    }

    private static IEnumerable<Guid> Ids(TrackedItem item)
    {
        if (item.JellyfinItemId is { } id && id != Guid.Empty)
        {
            yield return id;
        }

        foreach (var bar in item.BarItemIds)
        {
            yield return bar;
        }

        if (item.LibraryItemId is { } owner && owner != Guid.Empty)
        {
            yield return owner;
        }
    }
}
