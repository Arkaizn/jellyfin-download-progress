using System.Text.Json;

namespace Jellyfin.Plugin.DownloadProgress.Clients;

/// <summary>Result of a "Test connection" click. Plain words only, never a URL or key.</summary>
/// <param name="Ok">Whether the service answered with valid credentials.</param>
/// <param name="Message">What happened.</param>
/// <param name="Version">The service version, when known.</param>
public sealed record ConnectionTestResult(bool Ok, string Message, string? Version);

/// <summary>Checks that a configured service answers and accepts its credentials.</summary>
public sealed class ConnectionTester
{
    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConnectionTester"/> class.
    /// </summary>
    /// <param name="http">Service HTTP.</param>
    public ConnectionTester(ServiceHttp http)
    {
        _http = http;
    }

    /// <summary>Tests one service with the saved settings.</summary>
    /// <param name="service">The service.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    public async Task<ConnectionTestResult> TestAsync(ServiceKind service, CancellationToken cancellationToken)
    {
        if (!_http.IsConfigured(service))
        {
            return new ConnectionTestResult(false, "URL or credentials missing.", null);
        }

        try
        {
            switch (service)
            {
                case ServiceKind.Seerr:
                {
                    using var status = await _http.GetJsonAsync(service, "/api/v1/status", null, cancellationToken).ConfigureAwait(false);
                    using var me = await _http.GetJsonAsync(service, "/api/v1/auth/me", null, cancellationToken).ConfigureAwait(false);
                    return Ok(Str(status.RootElement, "version"));
                }

                case ServiceKind.Radarr:
                case ServiceKind.Sonarr:
                {
                    using var status = await _http.GetJsonAsync(service, "/api/v3/system/status", null, cancellationToken).ConfigureAwait(false);
                    return Ok(Str(status.RootElement, "version"));
                }

                case ServiceKind.Sabnzbd:
                {
                    using var q = await _http.GetJsonAsync(service, "/api", [new("mode", "queue"), new("limit", "1")], cancellationToken).ConfigureAwait(false);
                    if (q.RootElement.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
                    {
                        return new ConnectionTestResult(false, "SABnzbd refused the API key.", null);
                    }

                    var version = q.RootElement.TryGetProperty("queue", out var queue) ? Str(queue, "version") : null;
                    return Ok(version);
                }

                case ServiceKind.QBittorrent:
                {
                    using var info = await _http.GetJsonAsync(service, "/api/v2/transfer/info", null, cancellationToken).ConfigureAwait(false);
                    return Ok(null);
                }

                default:
                    return new ConnectionTestResult(false, "Unknown service.", null);
            }
        }
        catch (ServiceException ex)
        {
            var message = ex.StatusCode switch
            {
                401 or 403 => "The service refused the credentials.",
                null => "The service could not be reached (" + ex.Reason + ").",
                _ => "The service answered with an error (" + ex.Reason + ").",
            };
            return new ConnectionTestResult(false, message, null);
        }
    }

    private static ConnectionTestResult Ok(string? version) =>
        new(true, version is null ? "Connected." : "Connected, version " + version + ".", version);

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
