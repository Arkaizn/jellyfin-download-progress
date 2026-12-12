using Jellyfin.Plugin.DownloadProgress.Configuration;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Configuration;

public class JellyfinEnhancedCheckTests
{
    private static string Xml(params (string Name, bool On)[] values) =>
        "<?xml version=\"1.0\"?>\n<PluginConfiguration xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">"
        + string.Concat(values.Select(v => $"<{v.Name}>{(v.On ? "true" : "false")}</{v.Name}>"))
        + "<SonarrUrl>http://sonarr:8989</SonarrUrl></PluginConfiguration>";

    [Fact]
    public void Nothing_without_jellyfin_enhanced()
    {
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(false, Xml(("ArrSearchEnabled", true), ("DownloadsPageEnabled", true))));
    }

    [Fact]
    public void Nothing_with_its_defaults()
    {
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(true, null)); // Requests page and Search & Manage start off
    }

    [Fact]
    public void Names_the_poster_ring_switch_when_search_and_manage_is_on()
    {
        var n = Assert.Single(JellyfinEnhancedCheck.Evaluate(true, Xml(("ArrSearchEnabled", true))));
        Assert.Equal("Show download progress on artwork", n.Setting);
        Assert.Equal("Jellyfin Enhanced settings › *arr › Search & Manage", n.Where);
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(true, Xml(("ArrSearchEnabled", true), ("ArrStatusArtworkProgressEnabled", false))));
    }

    [Fact]
    public void Names_the_requests_page_downloads_switch()
    {
        var n = Assert.Single(JellyfinEnhancedCheck.Evaluate(true, Xml(("DownloadsPageEnabled", true))));
        Assert.Equal("Show Downloads in Requests Page", n.Setting);
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(true, Xml(("DownloadsPageEnabled", true), ("ShowDownloadsInRequests", false))));
    }

    [Fact]
    public void Both_together_and_a_broken_file_falls_back_to_defaults()
    {
        Assert.Equal(2, JellyfinEnhancedCheck.Evaluate(true, Xml(("ArrSearchEnabled", true), ("DownloadsPageEnabled", true))).Count);
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(true, "<PluginConfiguration><ArrSearchEnabled>true"));
        Assert.Empty(JellyfinEnhancedCheck.Evaluate(true, "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><PluginConfiguration><ArrSearchEnabled>&e;</ArrSearchEnabled></PluginConfiguration>"));
    }

    [Theory]
    [InlineData(true, "<PluginConfiguration><CalendarPageEnabled>true</CalendarPageEnabled></PluginConfiguration>", true)]
    [InlineData(true, "<PluginConfiguration><CalendarPageEnabled>false</CalendarPageEnabled></PluginConfiguration>", false)]
    [InlineData(true, null, false)] // JE's default: off
    [InlineData(false, "<PluginConfiguration><CalendarPageEnabled>true</CalendarPageEnabled></PluginConfiguration>", false)]
    public void Calendar_pill_only_with_jellyfin_enhanceds_calendar_page_on(bool installed, string? xml, bool on)
        => Assert.Equal(on, JellyfinEnhancedCheck.CalendarOn(installed, xml));
}
