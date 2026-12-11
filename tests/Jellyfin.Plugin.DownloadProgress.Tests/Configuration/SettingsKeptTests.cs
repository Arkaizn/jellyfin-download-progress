using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Api;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Configuration;

/// <summary>Saving one setting (or updating the plugin) must never reset another.</summary>
public class SettingsKeptTests
{
    private static PluginConfiguration NonDefault() => new()
    {
        SeerrUrl = "http://seerr.test:5055", RadarrUrl = "http://radarr.test:7878", SonarrUrl = "http://sonarr.test:8989",
        RadarrLinkUrl = "https://radarr.example.org", SonarrLinkUrl = "https://sonarr.example.org",
        SabnzbdUrl = "http://sab.test:8080", QbittorrentUrl = "http://qb.test:8080", QbittorrentUsername = "someone",
        GracePeriodSeconds = 77, ReadyRetentionHours = 48, NotFoundAfterDays = 45, ShowNotSearchedInHomeRow = true,
        DeleteSeerrRequestOnArrDelete = true, HiddenRowStates = ["Ready", "Waiting"], NotifyRequester = false, NotifyAdmins = false, WebhookIncludeRequesterName = false,
        GenericWebhookConfirmedHost = "ntfy.example.org", PlaceholderRoot = "/srv/placeholders",
        LibraryMappings = [new LibraryMapping { Source = "radarr", RootFolder = "/movies", LibraryName = "Movies", JellyfinPath = "/data/movies" }],
    };

    [Fact]
    public void Every_field_is_set_to_a_non_default_value_here()
    {
        // a new setting that this test does not set would not be checked below
        var fresh = JsonSerializer.SerializeToElement(new PluginConfiguration());
        var set = JsonSerializer.SerializeToElement(NonDefault());
        var same = fresh.EnumerateObject().Where(p => p.Value.GetRawText() == set.GetProperty(p.Name).GetRawText()).Select(p => p.Name).ToList();
        Assert.Empty(same);
    }

    [Fact]
    public void An_empty_save_keeps_every_value()
    {
        var before = NonDefault();
        var errors = new SettingsUpdateDto().ApplyTo(before, out var after);
        Assert.Empty(errors);
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
    }

    [Fact]
    public void Hidden_row_states_keep_only_known_names_in_row_order()
    {
        new SettingsUpdateDto { HiddenRowStates = ["Waiting", "bogus", "Ready"] }.ApplyTo(NonDefault(), out var after);
        Assert.Equal(["Ready", "Waiting"], after.HiddenRowStates);
    }

    [Fact]
    public void Saving_one_setting_changes_only_that_one()
    {
        var before = NonDefault();
        new SettingsUpdateDto { NotFoundAfterDays = 60 }.ApplyTo(before, out var after);
        before.NotFoundAfterDays = 60;
        Assert.Equal(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
    }
}
