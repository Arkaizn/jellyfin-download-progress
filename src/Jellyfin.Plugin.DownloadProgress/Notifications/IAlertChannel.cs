namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>One way to deliver alerts. A channel never throws for a delivery problem: it logs (no URLs) and drops.</summary>
public interface IAlertChannel
{
    /// <summary>Gets the channel name, for logs.</summary>
    string Name { get; }

    /// <summary>Delivers one alert.</summary>
    /// <param name="alert">Alert.</param>
    /// <param name="users">Jellyfin users it is for (channels for the admin, like the webhook, may ignore it).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Task.</returns>
    Task SendAsync(Alert alert, IReadOnlySet<Guid> users, CancellationToken cancellationToken);
}

/// <summary>Jellyfin's users, as far as alerts need them.</summary>
public interface IUserDirectory
{
    /// <summary>Ids of all admins.</summary>
    /// <returns>Ids.</returns>
    IReadOnlyList<Guid> Admins();
}
