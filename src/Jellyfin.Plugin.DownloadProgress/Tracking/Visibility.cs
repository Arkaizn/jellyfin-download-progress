using System;
using System.Collections.Generic;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Placeholders;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>What one Jellyfin user may see.</summary>
/// <param name="AllLibraries">The user has access to every library.</param>
/// <param name="Libraries">Names of the libraries the user has access to (when not all).</param>
/// <param name="ItemVisible">Jellyfin's own check for an item id: true or false, or null when Jellyfin does not know the id.</param>
public sealed record UserAccess(bool AllLibraries, IReadOnlySet<string> Libraries, Func<Guid, bool?> ItemVisible)
{
    /// <summary>Gets access to nothing (unknown user).</summary>
    public static UserAccess Nothing { get; } = new(false, new HashSet<string>(), _ => false);
}

/// <summary>
/// Whether a user may see a title: a normal user sees only titles of libraries their account can open, in every
/// view and alert (spec: library access). Admins are not filtered.
/// </summary>
public static class Visibility
{
    /// <summary>Decides for one card.</summary>
    /// <param name="item">The card.</param>
    /// <param name="access">The user's access.</param>
    /// <param name="config">Settings, for the library mapping of titles not in Jellyfin yet.</param>
    /// <returns>True when the user may see it.</returns>
    public static bool CanSee(TrackedItem item, UserAccess access, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(config);

        // Titles Jellyfin already has (the real item, a placeholder or the item an upgrade replaces): Jellyfin decides.
        var known = false;
        foreach (var id in Ids(item))
        {
            switch (access.ItemVisible(id))
            {
                case true: return true;
                case false: known = true; break;
            }
        }

        if (known)
        {
            return false;
        }

        if (access.AllLibraries)
        {
            return true;
        }

        // Not in Jellyfin yet: the library the title will go to, by the library mapping. Unknown library: hidden.
        var library = PlaceholderPlanner.Mapping(config, item)?.LibraryName;
        return !string.IsNullOrEmpty(library) && access.Libraries.Contains(library);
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
    }
}
