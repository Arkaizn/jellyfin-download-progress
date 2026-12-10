using System.Text;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Webhooks;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Webhooks;

public class WebhookAuthTests
{
    private static string Basic(string user, string password) =>
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password));

    [Fact]
    public void Accepts_bearer_and_basic_with_the_secret()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "secrets.json"));
        var secret = store.GetOrCreate(SecretName.InboundWebhookSecret);

        Assert.True(WebhookAuth.IsAuthorized("Bearer " + secret, store));
        Assert.True(WebhookAuth.IsAuthorized(Basic("anyone", secret), store));
        Assert.True(WebhookAuth.IsAuthorized(Basic(string.Empty, secret), store));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("Bearer wrong")]
    [InlineData("Basic !!!notbase64")]
    [InlineData("Token secret")]
    public void Rejects_missing_or_wrong_headers(string? header)
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "secrets.json"));
        store.GetOrCreate(SecretName.InboundWebhookSecret);
        Assert.False(WebhookAuth.IsAuthorized(header, store));
    }

    [Fact]
    public void Rejects_secret_in_user_name_or_with_empty_password()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "secrets.json"));
        var secret = store.GetOrCreate(SecretName.InboundWebhookSecret);
        Assert.False(WebhookAuth.IsAuthorized(Basic(secret, string.Empty), store));
        Assert.False(WebhookAuth.IsAuthorized(Basic(secret, "x"), store));
    }

    [Fact]
    public void Nothing_matches_before_a_secret_exists()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "secrets.json"));
        Assert.False(WebhookAuth.IsAuthorized("Bearer ", store));
        Assert.False(WebhookAuth.IsAuthorized(Basic("a", "b"), store));
    }

    [Theory]
    [InlineData("seerr", WebhookSource.Seerr)]
    [InlineData("Radarr", WebhookSource.Radarr)]
    [InlineData("SONARR", WebhookSource.Sonarr)]
    public void Known_sources_parse(string value, WebhookSource expected)
    {
        Assert.True(WebhookSources.TryParse(value, out var s));
        Assert.Equal(expected, s);
    }

    [Theory]
    [InlineData("lidarr")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_sources_do_not_parse(string? value) => Assert.False(WebhookSources.TryParse(value, out _));
}
