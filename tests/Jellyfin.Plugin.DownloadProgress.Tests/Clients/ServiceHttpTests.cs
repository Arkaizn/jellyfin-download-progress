using System.Net;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Clients;

public sealed class ServiceHttpTests : IDisposable
{
    private const string SabKey = "sab-api-key-0123456789abcdef";
    private const string RadarrKey = "radarr-api-key-0123456789";
    private readonly TempDir _dir = new();
    private readonly SecretStore _secrets;
    private readonly TestConfig _config = new();
    private readonly CapturingLogger<ServiceHttp> _log = new();

    public ServiceHttpTests()
    {
        _secrets = new SecretStore(Path.Combine(_dir.Path, "s.json"));
        _secrets.Set(SecretName.SabnzbdApiKey, SabKey);
        _secrets.Set(SecretName.RadarrApiKey, RadarrKey);
        _config.Current.SabnzbdUrl = "http://sabnzbd.internal:8080";
        _config.Current.RadarrUrl = "http://radarr.internal:7878";
    }

    public void Dispose() => _dir.Dispose();

    private ServiceHttp Create(FakeHandler handler) => new(new FakeHttpClientFactory(handler), _config, _secrets, _log);

    [Fact]
    public async Task Sabnzbd_key_goes_into_the_query_and_never_into_logs_or_errors()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}", HttpStatusCode.InternalServerError));
        using var http = Create(handler);
        var ex = await Assert.ThrowsAsync<ServiceException>(() => http.GetJsonAsync(ServiceKind.Sabnzbd, "/api", [new("mode", "queue")]));

        Assert.Contains("apikey=" + SabKey, handler.Requests[0].RequestUri!.Query, StringComparison.Ordinal);
        Assert.DoesNotContain(SabKey, ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("sabnzbd.internal", ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(SabKey, _log.All, StringComparison.Ordinal);
        Assert.DoesNotContain("sabnzbd.internal", _log.All, StringComparison.Ordinal);
        Assert.Contains("Sabnzbd GET /api failed: HTTP 500", _log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_service_error_carries_no_url()
    {
        var handler = new FakeHandler(r => throw new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known. (" + r.RequestUri + ")"));
        using var http = Create(handler);
        var ex = await Assert.ThrowsAsync<ServiceException>(() => http.GetJsonAsync(ServiceKind.Sabnzbd, "/api"));
        Assert.True(ex.Unreachable);
        Assert.DoesNotContain(SabKey, ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(SabKey, _log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Arr_key_goes_into_a_header_only()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{\"version\":\"7.0\"}"));
        using var http = Create(handler);
        using var doc = await http.GetJsonAsync(ServiceKind.Radarr, "/api/v3/system/status");
        var req = handler.Requests[0];
        Assert.Equal(RadarrKey, req.Headers.GetValues("X-Api-Key").Single());
        Assert.DoesNotContain(RadarrKey, req.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.Equal("http://radarr.internal:7878/api/v3/system/status", req.RequestUri.ToString());
    }

    [Fact]
    public async Task Redirects_are_refused()
    {
        var handler = new FakeHandler(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("http://evil.test/steal");
            return r;
        });
        using var http = Create(handler);
        var ex = await Assert.ThrowsAsync<ServiceException>(() => http.GetJsonAsync(ServiceKind.Radarr, "/api/v3/queue"));
        Assert.Equal("redirect refused", ex.Reason);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("api/v3/queue")]
    [InlineData("/api/../../etc")]
    [InlineData("//evil.test/x")]
    [InlineData("/api?x=1")]
    [InlineData("/x#y")]
    [InlineData("/http://evil.test")]
    public async Task Paths_must_be_fixed_relative_paths(string path)
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}"));
        using var http = Create(handler);
        await Assert.ThrowsAsync<ServiceException>(() => http.GetJsonAsync(ServiceKind.Radarr, path));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Query_values_are_escaped()
    {
        var handler = new FakeHandler(_ => FakeHandler.Json("{}"));
        using var http = Create(handler);
        using var _ = await http.GetJsonAsync(ServiceKind.Radarr, "/api/v3/movie", [new("term", "a&b=c d/../x")]);
        Assert.Equal("?term=a%26b%3Dc%20d%2F..%2Fx", handler.Requests[0].RequestUri!.Query);
    }

    [Fact]
    public void Not_configured_without_url_or_key()
    {
        using var http = Create(new FakeHandler(_ => FakeHandler.Json("{}")));
        Assert.True(http.IsConfigured(ServiceKind.Radarr));
        Assert.False(http.IsConfigured(ServiceKind.Sonarr));
        Assert.False(http.IsConfigured(ServiceKind.QBittorrent));
    }

    [Fact]
    public async Task QBittorrent_logs_in_with_form_and_reuses_the_cookie()
    {
        _config.Current.QbittorrentUrl = "http://qbit.internal:8080";
        _config.Current.QbittorrentUsername = "admin";
        _secrets.Set(SecretName.QbittorrentPassword, "qbit-pass-123");
        var handler = new FakeHandler(r =>
        {
            if (r.RequestUri!.AbsolutePath == "/api/v2/auth/login")
            {
                var resp = new HttpResponseMessage(HttpStatusCode.NoContent);
                resp.Headers.Add("Set-Cookie", "QBT_SID_8080=abc123; HttpOnly; path=/");
                return resp;
            }

            return FakeHandler.Json("[]");
        });
        using var http = Create(handler);
        using (await http.GetJsonAsync(ServiceKind.QBittorrent, "/api/v2/torrents/info"))
        {
        }

        using (await http.GetJsonAsync(ServiceKind.QBittorrent, "/api/v2/torrents/info"))
        {
        }

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("QBT_SID_8080=abc123", handler.Requests[1].Headers.GetValues("Cookie").Single());
        Assert.DoesNotContain("qbit-pass-123", handler.Requests[1].RequestUri!.ToString(), StringComparison.Ordinal);
    }
}
