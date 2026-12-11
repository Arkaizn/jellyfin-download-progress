using System.Net;
using System.Text;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// Admin webhooks (Discord, generic). The URL is a secret: read from the store at send time, checked again against
/// the rules (HTTPS, Discord shape, confirmed host), never logged. Redirects are not followed. A few tries, then
/// the message is dropped; it never blocks tracking.
/// </summary>
public sealed class WebhookChannel : IAlertChannel
{
    /// <summary>Name of the HTTP client (no redirects, no request logging).</summary>
    public const string HttpClientName = "DownloadProgress.Webhook";

    private static readonly TimeSpan[] Backoff = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10)];
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(30);

    private readonly IHttpClientFactory _http;
    private readonly SecretStore _secrets;
    private readonly IConfigProvider _config;
    private readonly ILogger<WebhookChannel> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;

    /// <summary>Initializes a new instance of the <see cref="WebhookChannel"/> class.</summary>
    /// <param name="http">HTTP client factory.</param>
    /// <param name="secrets">Secret store.</param>
    /// <param name="config">Settings.</param>
    /// <param name="logger">Logger.</param>
    public WebhookChannel(IHttpClientFactory http, SecretStore secrets, IConfigProvider config, ILogger<WebhookChannel> logger)
        : this(http, secrets, config, logger, Task.Delay)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="WebhookChannel"/> class with a custom delay (tests).</summary>
    /// <param name="http">HTTP client factory.</param>
    /// <param name="secrets">Secret store.</param>
    /// <param name="config">Settings.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="delay">Delay.</param>
    public WebhookChannel(IHttpClientFactory http, SecretStore secrets, IConfigProvider config, ILogger<WebhookChannel> logger, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _http = http;
        _secrets = secrets;
        _config = config;
        _logger = logger;
        _delay = delay;
    }

    /// <inheritdoc />
    public string Name => "webhook";

    /// <inheritdoc />
    public async Task SendAsync(Alert alert, IReadOnlySet<Guid> users, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(alert);
        var config = _config.Current;
        foreach (var (secret, label, body) in new[]
        {
            (SecretName.DiscordWebhookUrl, "Discord", (Func<string>)(() => WebhookPayloads.Discord(alert, config))),
            (SecretName.GenericWebhookUrl, "generic", () => WebhookPayloads.Generic(alert, config)),
        })
        {
            var url = _secrets.Get(secret);
            if (url is null)
            {
                continue;
            }

            if (SecretRules.Validate(secret, url, config) is not null)
            {
                _logger.LogWarning("The {Target} webhook target no longer passes the rules and was skipped", label);
                continue;
            }

            await PostAsync(new Uri(url), body(), label, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task PostAsync(Uri url, string json, string label, CancellationToken ct)
    {
        var client = _http.CreateClient(HttpClientName);
        for (var attempt = 0; ; attempt++)
        {
            TimeSpan? wait = null;
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await client.PostAsync(url, content, ct).ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (status is >= 200 and < 300)
                {
                    return;
                }

                if (status is >= 300 and < 400 || (status is >= 400 and < 500 && status != 429))
                {
                    _logger.LogWarning("The {Target} webhook refused a message (HTTP {Status}); it was dropped", label, status);
                    return; // a redirect is never followed; a client error will not get better by retrying
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests && response.Headers.RetryAfter?.Delta is { } after)
                {
                    wait = after < MaxRetryAfter ? after : MaxRetryAfter;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // unreachable or timed out: retry below (the exception text may hold the URL, so only its type is logged)
                _logger.LogDebug("The {Target} webhook could not be reached ({Error})", label, ex.GetType().Name);
            }

            if (attempt >= Backoff.Length)
            {
                _logger.LogWarning("The {Target} webhook could not take a message after {Tries} tries; it was dropped", label, attempt + 1);
                return;
            }

            await _delay(wait ?? Backoff[attempt], ct).ConfigureAwait(false);
        }
    }
}
