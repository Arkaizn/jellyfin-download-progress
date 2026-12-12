using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Reads a user's library access from Jellyfin.</summary>
public interface ILibraryAccess
{
    /// <summary>Gets the user's access.</summary>
    /// <param name="userId">The Jellyfin user.</param>
    /// <returns>The access, and a short signature of it that changes when the user's libraries change.</returns>
    (UserAccess Access, string Signature) For(Guid userId);

    /// <summary>Whether the user may see the card.</summary>
    /// <param name="userId">User.</param>
    /// <param name="item">Card.</param>
    /// <returns>True when visible.</returns>
    bool CanSee(Guid userId, TrackedItem item);
}

/// <summary>Library access from Jellyfin's user and library managers.</summary>
public sealed class LibraryAccess : ILibraryAccess
{
    private readonly IUserManager _users;
    private readonly ILibraryManager _library;
    private readonly IConfigProvider _config;

    /// <summary>Initializes a new instance of the <see cref="LibraryAccess"/> class.</summary>
    /// <param name="users">Users.</param>
    /// <param name="library">Library.</param>
    /// <param name="config">Settings.</param>
    public LibraryAccess(IUserManager users, ILibraryManager library, IConfigProvider config)
    {
        _users = users;
        _library = library;
        _config = config;
    }

    /// <inheritdoc />
    public (UserAccess Access, string Signature) For(Guid userId)
    {
        var user = userId == Guid.Empty ? null : _users.GetUserById(userId);
        if (user is null)
        {
            return (UserAccess.Nothing, "none");
        }

        var all = user.HasPermission(PermissionKind.EnableAllFolders);
        var enabled = all ? [] : user.GetPreferenceValues<Guid>(PreferenceKind.EnabledFolders).ToHashSet();
        var names = all
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : _library.GetVirtualFolders()
                .Where(f => Guid.TryParse(f.ItemId, out var g) && enabled.Contains(g))
                .Select(f => f.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool? Visible(Guid id) => _library.GetItemById(id) is { } it ? it.IsVisibleStandalone(user) : null;
        var signature = all ? "all" : string.Join(',', enabled.Order()).GetHashCode(StringComparison.Ordinal).ToString("x", CultureInfo.InvariantCulture);
        return (new UserAccess(all, names, Visible, userId), signature);
    }

    /// <inheritdoc />
    public bool CanSee(Guid userId, TrackedItem item) => Visibility.CanSee(item, For(userId).Access, _config.Current);
}
