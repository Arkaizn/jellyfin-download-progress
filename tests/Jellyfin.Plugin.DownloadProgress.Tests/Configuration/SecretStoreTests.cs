using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Api;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Configuration;

public class SecretStoreTests
{
    [Fact]
    public void Set_get_and_clear_round_trip_and_survive_a_new_instance()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "secrets.json");
        var store = new SecretStore(file);
        Assert.False(store.IsSet(SecretName.RadarrApiKey));

        store.Set(SecretName.RadarrApiKey, "radarr-key-123");
        Assert.Equal("radarr-key-123", new SecretStore(file).Get(SecretName.RadarrApiKey));

        store.Set(SecretName.RadarrApiKey, string.Empty);
        Assert.Null(new SecretStore(file).Get(SecretName.RadarrApiKey));
    }

    [Fact]
    public void File_is_readable_by_the_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "secrets.json");
        new SecretStore(file).Set(SecretName.SabnzbdApiKey, "x1234");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
    }

    [Fact]
    public void Generated_secrets_are_stable_until_regenerated()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "s.json"));
        var first = store.GetOrCreate(SecretName.InboundWebhookSecret);
        Assert.True(first.Length >= 40);
        Assert.Equal(first, store.GetOrCreate(SecretName.InboundWebhookSecret));
        Assert.NotEqual(first, store.Regenerate(SecretName.InboundWebhookSecret));
    }

    [Fact]
    public void Matches_only_the_exact_secret()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "s.json"));
        var secret = store.GetOrCreate(SecretName.InboundWebhookSecret);
        Assert.True(store.Matches(SecretName.InboundWebhookSecret, secret));
        Assert.False(store.Matches(SecretName.InboundWebhookSecret, secret + "x"));
        Assert.False(store.Matches(SecretName.InboundWebhookSecret, string.Empty));
        Assert.False(store.Matches(SecretName.InboundWebhookSecret, null));
        Assert.False(store.Matches(SecretName.RadarrApiKey, "anything"));
    }

    [Fact]
    public void Settings_response_contains_no_secret_value_except_the_inbound_secret()
    {
        using var dir = new TempDir();
        var store = new SecretStore(Path.Combine(dir.Path, "s.json"));
        var values = new Dictionary<SecretName, string>
        {
            [SecretName.SeerrApiKey] = "seerr-secret-value-1",
            [SecretName.RadarrApiKey] = "radarr-secret-value-2",
            [SecretName.SonarrApiKey] = "sonarr-secret-value-3",
            [SecretName.SabnzbdApiKey] = "sab-secret-value-4",
            [SecretName.QbittorrentPassword] = "qbit-secret-value-5",
            [SecretName.DiscordWebhookUrl] = "https://discord.com/api/webhooks/123456/abcdefghijklmnopqrstuvwx",
            [SecretName.GenericWebhookUrl] = "https://hooks.example.test/secret-path-6",
            [SecretName.VapidPrivateKey] = "vapid-private-7",
            [SecretName.MarkerKey] = "marker-key-8",
        };
        foreach (var (k, v) in values)
        {
            store.Set(k, v);
        }

        var json = JsonSerializer.Serialize(SettingsDto.From(new PluginConfiguration(), store));
        foreach (var v in values.Values)
        {
            Assert.DoesNotContain(v, json, StringComparison.Ordinal);
        }

        Assert.Contains(store.GetOrCreate(SecretName.InboundWebhookSecret), json, StringComparison.Ordinal);
        Assert.Contains("\"RadarrApiKey\":true", json, StringComparison.Ordinal);
        Assert.DoesNotContain("MarkerKey", json, StringComparison.Ordinal);
    }
}
