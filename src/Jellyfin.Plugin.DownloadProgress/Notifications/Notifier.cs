using System.Threading.Channels;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// Delivers the alerts each reconcile planned (<see cref="AlertPlanner"/>), off the tracking loop: a queue, one
/// sender. A full queue drops the oldest alert rather than slowing tracking down.
/// </summary>
public sealed class Notifier : IHostedService, IDisposable
{
    private readonly TrackingService _tracking;
    private readonly IEnumerable<IAlertChannel> _channels;
    private readonly IUserDirectory _users;
    private readonly IConfigProvider _config;
    private readonly ILogger<Notifier> _logger;
    private readonly ILibraryAccess? _access;
    private readonly Channel<Alert> _queue = Channel.CreateBounded<Alert>(new BoundedChannelOptions(200) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private CancellationTokenSource? _stop;
    private Task? _loop;

    /// <summary>Initializes a new instance of the <see cref="Notifier"/> class.</summary>
    /// <param name="tracking">Tracking.</param>
    /// <param name="channels">Delivery channels.</param>
    /// <param name="users">User directory.</param>
    /// <param name="config">Settings.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="access">Library access: a normal user is not told about titles outside their libraries.</param>
    public Notifier(TrackingService tracking, IEnumerable<IAlertChannel> channels, IUserDirectory users, IConfigProvider config, ILogger<Notifier> logger, ILibraryAccess? access = null)
    {
        _access = access;
        _tracking = tracking;
        _channels = channels;
        _users = users;
        _config = config;
        _logger = logger;
    }

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _stop = new CancellationTokenSource();
        _tracking.Reconciled += OnReconciled;
        _loop = Task.Run(() => RunAsync(_stop.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _tracking.Reconciled -= OnReconciled;
        _queue.Writer.TryComplete();
        if (_stop is not null)
        {
            await _stop.CancelAsync().ConfigureAwait(false);
        }

        if (_loop is not null)
        {
            await Task.WhenAny(_loop, Task.Delay(TimeSpan.FromSeconds(5), cancellationToken)).ConfigureAwait(false);
        }
    }

    /// <summary>Delivers one alert now (tests and the queue).</summary>
    /// <param name="alert">Alert.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Task.</returns>
    public async Task DeliverAsync(Alert alert, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var admins = _users.Admins();
        var users = Receivers.For(alert, _config.Current, admins);
        if (_access is not null)
        {
            var item = _tracking.Current.Items.FirstOrDefault(i => i.Key == alert.Key)
                ?? new TrackedItem { Key = alert.Key, IsMovie = alert.SeasonNumber is null, SeasonNumber = alert.SeasonNumber, JellyfinItemId = alert.JellyfinItemId };
            users = Receivers.OnlyVisible(users, admins, u => _access.CanSee(u, item));
        }

        _logger.LogInformation("Alert {Kind} for {Key} to {Count} user(s)", alert.Kind, alert.Key, users.Count);
        foreach (var channel in _channels)
        {
            try
            {
                await channel.SendAsync(alert, users, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning("The {Channel} channel failed for an alert ({Error})", channel.Name, ex.GetType().Name);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose() => _stop?.Dispose();

    private void OnReconciled(object? sender, ReconcileResult result)
    {
        foreach (var alert in result.Alerts)
        {
            _queue.Writer.TryWrite(alert);
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        try
        {
            await foreach (var alert in _queue.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                await DeliverAsync(alert, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }
}
