using Jellyfin.Plugin.DownloadProgress.Api;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Configuration;

public class SettingsValidationTests
{
    [Theory]
    [InlineData("http://radarr:7878", "http://radarr:7878")]
    [InlineData("https://host.example/radarr/", "https://host.example/radarr")]
    [InlineData("  http://10.0.0.5:8080  ", "http://10.0.0.5:8080")]
    [InlineData("", "")]
    public void Valid_base_urls_are_normalized(string input, string expected)
    {
        Assert.Equal(expected, ServiceHttp.NormalizeBaseUrl(input));
    }

    [Theory]
    [InlineData("ftp://radarr")]
    [InlineData("radarr:7878")]
    [InlineData("http://user:pass@radarr:7878")]
    [InlineData("http://radarr:7878/?apikey=x")]
    [InlineData("http://radarr:7878/#x")]
    [InlineData("file:///etc/passwd")]
    public void Invalid_base_urls_are_refused(string input)
    {
        Assert.Null(ServiceHttp.NormalizeBaseUrl(input));
    }

    [Fact]
    public void Update_validates_urls_and_ranges()
    {
        var update = new SettingsUpdateDto { RadarrUrl = "http://user:pw@radarr", GracePeriodSeconds = -1, PlaceholderRoot = "relative/path" };
        var errors = update.ApplyTo(new PluginConfiguration(), out _);
        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void Update_keeps_unspecified_values()
    {
        var current = new PluginConfiguration { SonarrUrl = "http://sonarr:8989", GracePeriodSeconds = 45 };
        var errors = new SettingsUpdateDto { RadarrUrl = "http://radarr:7878/" }.ApplyTo(current, out var updated);
        Assert.Empty(errors);
        Assert.Equal("http://radarr:7878", updated.RadarrUrl);
        Assert.Equal("http://sonarr:8989", updated.SonarrUrl);
        Assert.Equal(45, updated.GracePeriodSeconds);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(365, true)]
    [InlineData(366, false)]
    public void Digital_release_estimate_days_must_be_between_1_and_365(int days, bool valid)
    {
        var errors = new SettingsUpdateDto { EstimateDigitalRelease = true, EstimateDigitalAfterDays = days }.ApplyTo(new PluginConfiguration(), out var updated);
        Assert.Equal(valid, errors.Count == 0);
        Assert.True(updated.EstimateDigitalRelease);
        Assert.Equal(days, updated.EstimateDigitalAfterDays);
    }

    [Fact]
    public void Update_without_the_digital_release_estimate_keeps_it()
    {
        var current = new PluginConfiguration { EstimateDigitalRelease = true, EstimateDigitalAfterDays = 90 };
        var errors = new SettingsUpdateDto { RadarrUrl = "http://radarr:7878/" }.ApplyTo(current, out var updated);
        Assert.Empty(errors);
        Assert.True(updated.EstimateDigitalRelease);
        Assert.Equal(90, updated.EstimateDigitalAfterDays);
    }

    [Fact]
    public void The_digital_release_estimate_is_off_by_default_with_60_days()
    {
        var fresh = new PluginConfiguration();
        Assert.False(fresh.EstimateDigitalRelease);
        Assert.Equal(60, fresh.EstimateDigitalAfterDays);
    }

    [Theory]
    [InlineData("https://discord.com/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWxYz_-0123456789", true)]
    [InlineData("https://discordapp.com/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWx", true)]
    [InlineData("http://discord.com/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWx", false)]
    [InlineData("https://discord.com.evil.test/api/webhooks/123456789012345678/AbCdEfGhIjKlMnOpQrStUvWx", false)]
    [InlineData("https://evil.test/?u=https://discord.com/api/webhooks/1/x", false)]
    public void Discord_webhooks_must_match_discords_shape(string url, bool valid)
    {
        var error = SecretRules.Validate(SecretName.DiscordWebhookUrl, url, new PluginConfiguration());
        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void Generic_webhooks_need_https_and_a_confirmed_host()
    {
        var config = new PluginConfiguration();
        Assert.NotNull(SecretRules.Validate(SecretName.GenericWebhookUrl, "http://ntfy.example.test/topic", config));
        Assert.NotNull(SecretRules.Validate(SecretName.GenericWebhookUrl, "https://ntfy.example.test/topic", config));
        config.GenericWebhookConfirmedHost = "ntfy.example.test";
        Assert.Null(SecretRules.Validate(SecretName.GenericWebhookUrl, "https://ntfy.example.test/topic", config));
        Assert.NotNull(SecretRules.Validate(SecretName.GenericWebhookUrl, "https://other.example.test/topic", config));
    }

    [Theory]
    [InlineData("/data/placeholders", true)]
    [InlineData("/placeholders", false)]
    [InlineData("/", false)]
    [InlineData("/data/movies/placeholders", false)]
    [InlineData("/data", false)]
    [InlineData("placeholders", false)]
    public void Placeholder_folder_never_overlaps_media(string root, bool valid)
    {
        var update = new SettingsUpdateDto
        {
            PlaceholderRoot = root,
            LibraryMappings = [new LibraryMapping { Source = "radarr", RootFolder = "/media/movies", JellyfinPath = "/data/movies", LibraryName = "Movies" }],
        };
        Assert.Equal(valid, update.ApplyTo(new PluginConfiguration(), out _).Count == 0);
    }
}
