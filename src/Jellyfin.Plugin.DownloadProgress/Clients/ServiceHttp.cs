using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Clients;

/// <summary>
/// The only way the plugin talks to Seerr, Radarr, Sonarr, SABnzbd and qBittorrent.
/// <list type="bullet">
/// <item>Calls go only to the base URL an admin configured, plus a fixed path from plugin code. No caller
/// can pass a URL, host or path from a browser (no SSRF, no open proxy).</item>
/// <item>Credentials are added here and nowhere else. Redirects are not followed, so a key never travels to
/// another host.</item>
/// <item>Errors and logs carry the service name, method, path and status only: never the full URL
/// (SABnzbd takes its key in the query string), headers or bodies.</item>
/// </list>
/// </summary>
public sealed class ServiceHttp : IDisposable
{
    /// <summary>Name of the HttpClient registration (no redirects, no cookies).</summary>
    public const string HttpClientName = "DownloadProgress.Services";

    // A busy download client (SABnzbd while it unpacks) can take several seconds to answer.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromSeconds(1);

    private readonly IHttpClientFactory _factory;
    private readonly IConfigProvider _config;
    private readonly SecretStore _secrets;
    private readonly ILogger<ServiceHttp> _logger;
    private readonly SemaphoreSlim _qbitLogin = new(1, 1);
    private string? _qbitCookie;
    private readonly long[] _requests = new long[Enum.GetValues<ServiceKind>().Length];
    private readonly DateTimeOffset _countingSince = DateTimeOffset.UtcNow;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceHttp"/> class.
    /// </summary>
    /// <param name="factory">HTTP client factory.</param>
    /// <param name="config">Configuration.</param>
    /// <param name="secrets">Secret store.</param>
    /// <param name="logger">Logger.</param>
    public ServiceHttp(IHttpClientFactory factory, IConfigProvider config, SecretStore secrets, ILogger<ServiceHttp> logger)
    {
        _factory = factory;
        _config = config;
        _secrets = secrets;
        _logger = logger;
    }

    /// <inheritdoc />
    public void Dispose() => _qbitLogin.Dispose();

    /// <summary>Gets the time the request counters started (plugin start).</summary>
    public DateTimeOffset CountingSince => _countingSince;

    /// <summary>Gets how many requests went to each service since start (for diagnostics and the idle check).</summary>
    /// <returns>Counts by service.</returns>
    public IReadOnlyDictionary<ServiceKind, long> RequestCounts()
        => Enum.GetValues<ServiceKind>().ToDictionary(k => k, k => Interlocked.Read(ref _requests[(int)k]));

    /// <summary>Forgets the qBittorrent session (after its settings changed).</summary>
    public void ResetSessions() => _qbitCookie = null;

    /// <summary>
    /// Validates and normalizes an admin-entered base URL: absolute http(s), no user info, no query or fragment.
    /// </summary>
    /// <param name="raw">The entered value.</param>
    /// <returns>The normalized URL without trailing slash, empty for empty input, or null when invalid.</returns>
    public static string? NormalizeBaseUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    /// <summary>Gets whether a service has a URL and its credentials.</summary>
    /// <param name="service">The service.</param>
    /// <returns>True when it can be called.</returns>
    public bool IsConfigured(ServiceKind service)
    {
        if (string.IsNullOrEmpty(BaseUrl(service)))
        {
            return false;
        }

        return service switch
        {
            ServiceKind.QBittorrent => !string.IsNullOrEmpty(_config.Current.QbittorrentUsername)
                                       && _secrets.IsSet(SecretName.QbittorrentPassword),
            _ => _secrets.IsSet(KeyFor(service)),
        };
    }

    /// <summary>GET a JSON document.</summary>
    /// <param name="service">The service.</param>
    /// <param name="path">Fixed path starting with "/".</param>
    /// <param name="query">Query parameters (values are escaped).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The parsed document.</returns>
    public async Task<JsonDocument> GetJsonAsync(
        ServiceKind service,
        string path,
        IEnumerable<KeyValuePair<string, string>>? query = null,
        CancellationToken cancellationToken = default)
    {
        return await SendAsync(service, HttpMethod.Get, path, query, null, cancellationToken).ConfigureAwait(false)
               ?? throw new ServiceException(service, "empty answer", 200);
    }

    /// <summary>Sends a request with an optional JSON body; returns the JSON answer or null for empty/non-JSON answers.</summary>
    /// <param name="service">The service.</param>
    /// <param name="method">HTTP method.</param>
    /// <param name="path">Fixed path starting with "/".</param>
    /// <param name="query">Query parameters.</param>
    /// <param name="jsonBody">Body to serialize as JSON, or null.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The parsed answer or null.</returns>
    public Task<JsonDocument?> SendAsync(
        ServiceKind service,
        HttpMethod method,
        string path,
        IEnumerable<KeyValuePair<string, string>>? query,
        object? jsonBody,
        CancellationToken cancellationToken = default)
    {
        return SendCoreAsync(service, method, path, query, jsonBody is null ? null : () => JsonContent.Create(jsonBody), cancellationToken);
    }

    /// <summary>Sends a form-encoded POST (qBittorrent actions).</summary>
    /// <param name="service">The service.</param>
    /// <param name="path">Fixed path starting with "/".</param>
    /// <param name="form">Form fields.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The parsed answer or null.</returns>
    public Task<JsonDocument?> PostFormAsync(
        ServiceKind service,
        string path,
        IEnumerable<KeyValuePair<string, string>> form,
        CancellationToken cancellationToken = default)
    {
        var fields = form.ToList();
        return SendCoreAsync(service, HttpMethod.Post, path, null, () => new FormUrlEncodedContent(fields), cancellationToken);
    }

    /// <summary>Builds the request URI (base URL from configuration, fixed path, escaped query). Internal for tests.</summary>
    /// <param name="service">The service.</param>
    /// <param name="path">Fixed path.</param>
    /// <param name="query">Query parameters, without credentials.</param>
    /// <returns>The URI.</returns>
    internal Uri BuildUri(ServiceKind service, string path, IEnumerable<KeyValuePair<string, string>>? query)
    {
        ValidatePath(service, path);
        var baseUrl = BaseUrl(service);
        if (string.IsNullOrEmpty(baseUrl))
        {
            throw new ServiceException(service, "not configured");
        }

        var all = new List<KeyValuePair<string, string>>(query ?? []);
        if (service == ServiceKind.Sabnzbd)
        {
            all.Add(new("output", "json"));
            all.Add(new("apikey", _secrets.Get(SecretName.SabnzbdApiKey) ?? string.Empty));
        }

        var sb = new StringBuilder(baseUrl).Append(path);
        for (var i = 0; i < all.Count; i++)
        {
            sb.Append(i == 0 ? '?' : '&')
              .Append(Uri.EscapeDataString(all[i].Key))
              .Append('=')
              .Append(Uri.EscapeDataString(all[i].Value));
        }

        return new Uri(sb.ToString(), UriKind.Absolute);
    }

    private static void ValidatePath(ServiceKind service, string path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/' || path.Contains("://", StringComparison.Ordinal)
            || path.Contains("..", StringComparison.Ordinal) || path.Contains('?', StringComparison.Ordinal)
            || path.Contains('#', StringComparison.Ordinal) || path.Contains('\\', StringComparison.Ordinal)
            || path.StartsWith("//", StringComparison.Ordinal))
        {
            throw new ServiceException(service, "invalid path");
        }
    }

    private static SecretName KeyFor(ServiceKind service) => service switch
    {
        ServiceKind.Seerr => SecretName.SeerrApiKey,
        ServiceKind.Radarr => SecretName.RadarrApiKey,
        ServiceKind.Sonarr => SecretName.SonarrApiKey,
        ServiceKind.Sabnzbd => SecretName.SabnzbdApiKey,
        ServiceKind.QBittorrent => SecretName.QbittorrentPassword,
        _ => throw new ArgumentOutOfRangeException(nameof(service)),
    };

    private string? BaseUrl(ServiceKind service)
    {
        var c = _config.Current;
        var raw = service switch
        {
            ServiceKind.Seerr => c.SeerrUrl,
            ServiceKind.Radarr => c.RadarrUrl,
            ServiceKind.Sonarr => c.SonarrUrl,
            ServiceKind.Sabnzbd => c.SabnzbdUrl,
            ServiceKind.QBittorrent => c.QbittorrentUrl,
            _ => null,
        };
        return NormalizeBaseUrl(raw);
    }

    private async Task<JsonDocument?> SendCoreAsync(
        ServiceKind service,
        HttpMethod method,
        string path,
        IEnumerable<KeyValuePair<string, string>>? query,
        Func<HttpContent>? content,
        CancellationToken cancellationToken)
    {
        var uri = BuildUri(service, path, query);
        var retried = false; // a read that timed out or found no connection is tried once more
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var request = new HttpRequestMessage(method, uri);
            if (content is not null)
            {
                request.Content = content();
            }

            await AddAuthAsync(service, request, cancellationToken).ConfigureAwait(false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            Interlocked.Increment(ref _requests[(int)service]);

            HttpResponseMessage response;
            try
            {
                response = await _factory.CreateClient(HttpClientName)
                    .SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (method == HttpMethod.Get && !retried)
                {
                    retried = true;
                    attempt--;
                    await Task.Delay(RetryAfter, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                throw Fail(service, method, path, "timed out", null);
            }
            catch (HttpRequestException ex)
            {
                if (method == HttpMethod.Get && !retried)
                {
                    retried = true;
                    attempt--;
                    await Task.Delay(RetryAfter, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                // ex.Message can contain the host; only the error kind is kept.
                throw Fail(service, method, path, "unreachable (" + ex.HttpRequestError + ")", null);
            }

            using (response)
            {
                if (service == ServiceKind.QBittorrent && response.StatusCode == HttpStatusCode.Forbidden && attempt == 0)
                {
                    _qbitCookie = null; // session expired: log in again once
                    continue;
                }

                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    throw Fail(service, method, path, "redirect refused", (int)response.StatusCode);
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw Fail(service, method, path, "HTTP " + (int)response.StatusCode, (int)response.StatusCode);
                }

                var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(text) || (text[0] != '{' && text[0] != '['))
                {
                    return null;
                }

                try
                {
                    return JsonDocument.Parse(text);
                }
                catch (JsonException)
                {
                    throw Fail(service, method, path, "invalid JSON answer", (int)response.StatusCode);
                }
            }
        }

        throw Fail(service, method, path, "login refused", 403);
    }

    private ServiceException Fail(ServiceKind service, HttpMethod method, string path, string reason, int? status)
    {
        _logger.LogWarning("{Service} {Method} {Path} failed: {Reason}", service, method.Method, path, reason);
        return new ServiceException(service, reason, status);
    }

    private async Task AddAuthAsync(ServiceKind service, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        switch (service)
        {
            case ServiceKind.Seerr:
            case ServiceKind.Radarr:
            case ServiceKind.Sonarr:
                request.Headers.Add("X-Api-Key", _secrets.Get(KeyFor(service)) ?? string.Empty);
                break;
            case ServiceKind.QBittorrent:
                var cookie = await QbitCookieAsync(cancellationToken).ConfigureAwait(false);
                request.Headers.Add("Cookie", cookie);
                request.Headers.Referrer = new Uri(BaseUrl(service) + "/");
                break;
            case ServiceKind.Sabnzbd:
            default:
                break; // SABnzbd: key added to the query in BuildUri
        }

        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    private async Task<string> QbitCookieAsync(CancellationToken cancellationToken)
    {
        if (_qbitCookie is not null)
        {
            return _qbitCookie;
        }

        await _qbitLogin.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_qbitCookie is not null)
            {
                return _qbitCookie;
            }

            var uri = BuildUri(ServiceKind.QBittorrent, "/api/v2/auth/login", null);
            using var request = new HttpRequestMessage(HttpMethod.Post, uri)
            {
                Content = new FormUrlEncodedContent(
                [
                    new("username", _config.Current.QbittorrentUsername),
                    new("password", _secrets.Get(SecretName.QbittorrentPassword) ?? string.Empty),
                ]),
            };
            request.Headers.Referrer = new Uri(BaseUrl(ServiceKind.QBittorrent) + "/");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            HttpResponseMessage response;
            Interlocked.Increment(ref _requests[(int)ServiceKind.QBittorrent]);
            try
            {
                response = await _factory.CreateClient(HttpClientName).SendAsync(request, timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                throw Fail(ServiceKind.QBittorrent, HttpMethod.Post, "/api/v2/auth/login", "unreachable", null);
            }

            using (response)
            {
                // qBittorrent 5 answers 204; older versions 200 "Ok." / "Fails.". The cookie name differs too
                // (SID or QBT_SID_<port>).
                var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var cookie = response.Headers.TryGetValues("Set-Cookie", out var values)
                    ? values.Select(v => v.Split(';', 2)[0]).FirstOrDefault(v => v.StartsWith("SID=", StringComparison.Ordinal)
                                            || v.StartsWith("QBT_SID_", StringComparison.Ordinal))
                    : null;
                if (!response.IsSuccessStatusCode || cookie is null || text.Trim() == "Fails.")
                {
                    throw Fail(ServiceKind.QBittorrent, HttpMethod.Post, "/api/v2/auth/login", "login refused", (int)response.StatusCode);
                }

                _qbitCookie = cookie;
                return cookie;
            }
        }
        finally
        {
            _qbitLogin.Release();
        }
    }
}
