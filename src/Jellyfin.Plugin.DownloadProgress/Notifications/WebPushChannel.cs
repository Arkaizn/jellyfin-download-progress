using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// Web push to the browsers that opted in (also with Jellyfin closed). The payload carries only title, state and a
/// link relative to the server (the service worker resolves it), so no address leaves the server. Endpoints are
/// checked against the known push services again before each send, never logged, and dropped when the push service
/// says they are gone.
/// </summary>
public sealed class WebPushChannel : IAlertChannel
{
    /// <summary>Name of the HTTP client (no redirects, no request logging).</summary>
    public const string HttpClientName = "DownloadProgress.Push";

    /// <summary>
    /// Sent only to Apple, whose push service refuses tokens without a contact. It is a neutral placeholder, so no
    /// personal address leaves the server. Google, Mozilla and Microsoft get no contact at all.
    /// </summary>
    public const string AppleContact = "mailto:webpush@example.com";

    private readonly IHttpClientFactory _http;
    private readonly PushSubscriptions _subscriptions;
    private readonly VapidKeys _vapid;
    private readonly TimeProvider _time;
    private readonly ILogger<WebPushChannel> _logger;

    /// <summary>Initializes a new instance of the <see cref="WebPushChannel"/> class.</summary>
    /// <param name="http">HTTP client factory.</param>
    /// <param name="subscriptions">Subscriptions.</param>
    /// <param name="vapid">VAPID keys.</param>
    /// <param name="time">Clock.</param>
    /// <param name="logger">Logger.</param>
    public WebPushChannel(IHttpClientFactory http, PushSubscriptions subscriptions, VapidKeys vapid, TimeProvider time, ILogger<WebPushChannel> logger)
    {
        _http = http;
        _subscriptions = subscriptions;
        _vapid = vapid;
        _time = time;
        _logger = logger;
    }

    /// <inheritdoc />
    public string Name => "web push";

    /// <summary>The contact for a push service's VAPID token: only Apple gets one.</summary>
    /// <param name="pushService">Endpoint of the subscription.</param>
    /// <returns>The contact, or null.</returns>
    public static string? ContactFor(Uri pushService)
    {
        ArgumentNullException.ThrowIfNull(pushService);
        return pushService.Host.EndsWith(".push.apple.com", StringComparison.OrdinalIgnoreCase) ? AppleContact : null;
    }

    /// <summary>The push payload: what the service worker shows.</summary>
    /// <param name="alert">Alert.</param>
    /// <returns>JSON bytes.</returns>
    public static byte[] Payload(Alert alert)
    {
        ArgumentNullException.ThrowIfNull(alert);
        return JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["title"] = MessageText.Header(alert),
            ["body"] = MessageText.Body(alert),
            ["tag"] = alert.Key,
            ["path"] = alert.JellyfinItemId is { } id ? $"web/#/details?id={id:N}" : "web/#/home",
        });
    }

    /// <inheritdoc />
    public async Task SendAsync(Alert alert, IReadOnlySet<Guid> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        ArgumentNullException.ThrowIfNull(users);
        var subs = _subscriptions.For(users);
        if (subs.Count == 0)
        {
            return;
        }

        var payload = Payload(alert);
        var client = _http.CreateClient(HttpClientName);
        foreach (var sub in subs)
        {
            if (!PushEndpoints.IsAllowed(sub.Endpoint, out var uri)
                || WebPushCrypto.FromB64(sub.P256dh) is not { } key || WebPushCrypto.FromB64(sub.Auth) is not { } auth)
            {
                _subscriptions.Forget(sub.Endpoint);
                continue;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, uri);
                request.Content = new ByteArrayContent(WebPushCrypto.Encrypt(payload, key, auth));
                request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                request.Content.Headers.ContentEncoding.Add("aes128gcm");
                request.Headers.TryAddWithoutValidation("TTL", "86400");
                request.Headers.TryAddWithoutValidation("Urgency", alert.Kind is AlertKind.Ready or AlertKind.EpisodesReady ? "normal" : "high");
                request.Headers.TryAddWithoutValidation("Authorization", WebPushCrypto.VapidAuthorization(
                    _vapid.Key, uri!.GetLeftPart(UriPartial.Authority), ContactFor(uri), _time.GetUtcNow().AddHours(12)));
                using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                {
                    _subscriptions.Forget(sub.Endpoint); // the browser unsubscribed or the subscription expired
                }
                else if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("A push service refused a message (HTTP {Status}, {Service})", (int)response.StatusCode, uri.Host);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or ArgumentException && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("A push message could not be sent ({Error})", ex.GetType().Name);
            }
        }
    }
}
