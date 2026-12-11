using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>In-app message to every open session of the receivers (Jellyfin Web, Desktop and phone apps).</summary>
public sealed class SessionChannel : IAlertChannel
{
    private readonly ISessionManager _sessions;
    private readonly ILogger<SessionChannel> _logger;

    /// <summary>Initializes a new instance of the <see cref="SessionChannel"/> class.</summary>
    /// <param name="sessions">Session manager.</param>
    /// <param name="logger">Logger.</param>
    public SessionChannel(ISessionManager sessions, ILogger<SessionChannel> logger)
    {
        _sessions = sessions;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "in-app message";

    /// <inheritdoc />
    public async Task SendAsync(Alert alert, IReadOnlySet<Guid> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(users);
        var command = new MessageCommand { Header = MessageText.Header(alert), Text = MessageText.Body(alert), TimeoutMs = 15000 };
        foreach (var session in _sessions.Sessions.Where(s => users.Contains(s.UserId) && s.SupportsRemoteControl).ToList())
        {
            try
            {
                await _sessions.SendMessageCommand(null!, session.Id, command, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("An in-app message could not be delivered to a {Client} session ({Error}: {Message})", session.Client, ex.GetType().Name, ex.Message);
            }
        }
    }
}
