using Jellyfin.Data;
using Jellyfin.Database.Implementations.Enums;
using MediaBrowser.Controller.Library;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>Admins from Jellyfin's user manager.</summary>
public sealed class UserDirectory : IUserDirectory
{
    private readonly IUserManager _users;

    /// <summary>Initializes a new instance of the <see cref="UserDirectory"/> class.</summary>
    /// <param name="users">User manager.</param>
    public UserDirectory(IUserManager users) => _users = users;

    /// <inheritdoc />
    public IReadOnlyList<Guid> Admins() =>
        _users.GetUsers().Where(u => u.HasPermission(PermissionKind.IsAdministrator)).Select(u => u.Id).ToList();
}
