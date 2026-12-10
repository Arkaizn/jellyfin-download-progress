using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;

namespace Jellyfin.Plugin.DownloadProgress.Clients;

/// <summary>Typed reads from the configured services.</summary>
public interface IServiceApi
{
    /// <summary>Whether a service has a URL and credentials.</summary>
    /// <param name="service">Service.</param>
    /// <returns>True when configured.</returns>
    bool IsConfigured(ServiceKind service);

    /// <summary>GET and deserialize.</summary>
    /// <typeparam name="T">Result type.</typeparam>
    /// <param name="service">Service.</param>
    /// <param name="path">Fixed path.</param>
    /// <param name="query">Query.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The value.</returns>
    Task<T> GetAsync<T>(ServiceKind service, string path, IEnumerable<KeyValuePair<string, string>>? query, CancellationToken cancellationToken);
}

/// <summary><see cref="IServiceApi"/> over <see cref="ServiceHttp"/>.</summary>
public sealed class ServiceApi : IServiceApi
{
    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="ServiceApi"/> class.
    /// </summary>
    /// <param name="http">HTTP layer.</param>
    public ServiceApi(ServiceHttp http) => _http = http;

    /// <inheritdoc />
    public bool IsConfigured(ServiceKind service) => _http.IsConfigured(service);

    /// <inheritdoc />
    public async Task<T> GetAsync<T>(ServiceKind service, string path, IEnumerable<KeyValuePair<string, string>>? query, CancellationToken cancellationToken)
    {
        using var doc = await _http.GetJsonAsync(service, path, query, cancellationToken).ConfigureAwait(false);
        try
        {
            return doc.Deserialize<T>(Json.Options) ?? throw new ServiceException(service, "empty answer", 200);
        }
        catch (JsonException)
        {
            throw new ServiceException(service, "unexpected answer", 200);
        }
    }
}
