using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Notifications;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Notifications;

public sealed class WebhookTests : IDisposable
{
    private const string Discord = "https://discord.com/api/webhooks/123456789012345678/Abc_def-ghiJKLmnopQRSTuvwxyz0123456789";
    private readonly TempDir _dir = new();
    private readonly TestConfig _config = new();
    private readonly CapturingLogger<WebhookChannel> _log = new();
    private readonly List<TimeSpan> _waits = [];

    private static Alert Failed(string title = "Tears of Steel") => new(
        AlertKind.Attention, "movie:133701", title, 2012, null, "https://image.tmdb.org/t/p/w342/p.jpg", Guid.NewGuid(),
        [new Requester(Guid.NewGuid(), "alice")], AttentionReason.DownloadFailed, []);

    private (WebhookChannel Channel, FakeHandler Handler) Make(Func<HttpRequestMessage, HttpResponseMessage> respond, string? url = Discord)
    {
        var secrets = new SecretStore(Path.Combine(_dir.Path, "secrets.json"));
        if (url is not null)
        {
            secrets.Set(SecretName.DiscordWebhookUrl, url);
        }

        var handler = new FakeHandler(respond);
        var channel = new WebhookChannel(new FakeHttpClientFactory(handler), secrets, _config, _log, (t, _) =>
        {
            _waits.Add(t);
            return Task.CompletedTask;
        });
        return (channel, handler);
    }

    [Fact]
    public void Discord_message_carries_only_the_allowed_fields()
    {
        var json = WebhookPayloads.Discord(Failed(), _config.Current);
        using var doc = JsonDocument.Parse(json);
        var embed = doc.RootElement.GetProperty("embeds")[0];
        Assert.Equal("Tears of Steel (2012)", embed.GetProperty("title").GetString());
        Assert.Equal("Needs attention: download failed\nRequested by alice", embed.GetProperty("description").GetString());
        Assert.Equal("https://image.tmdb.org/t/p/w342/p.jpg", embed.GetProperty("thumbnail").GetProperty("url").GetString());
        Assert.Equal(0, doc.RootElement.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength());
        Assert.DoesNotContain("movie:", json, StringComparison.Ordinal);
        Assert.DoesNotContain("http://", json, StringComparison.Ordinal);
    }

    [Fact]
    public void With_the_name_switch_off_no_name_goes_out()
    {
        _config.Current.WebhookIncludeRequesterName = false;
        Assert.DoesNotContain("alice", WebhookPayloads.Discord(Failed(), _config.Current), StringComparison.Ordinal);
        Assert.DoesNotContain("alice", WebhookPayloads.Generic(Failed(), _config.Current), StringComparison.Ordinal);
    }

    [Fact]
    public void Generic_message_has_the_same_allow_list()
    {
        using var doc = JsonDocument.Parse(WebhookPayloads.Generic(Failed(), _config.Current));
        var names = doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(["kind", "posterUrl", "requestedBy", "state", "title", "year"], names);
    }

    [Fact]
    public async Task Sends_one_message_to_the_stored_url()
    {
        var (channel, handler) = Make(_ => new HttpResponseMessage(HttpStatusCode.NoContent));
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(Discord, request.RequestUri!.ToString());
        Assert.Equal(HttpMethod.Post, request.Method);
    }

    [Fact]
    public async Task A_redirect_is_not_followed_and_not_retried()
    {
        var (channel, handler) = Make(_ =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Redirect);
            r.Headers.Location = new Uri("https://169.254.169.254/latest/meta-data");
            return r;
        });
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        Assert.Single(handler.Requests);
        Assert.DoesNotContain(handler.Requests, r => r.RequestUri!.Host == "169.254.169.254");
    }

    [Fact]
    public async Task Server_errors_are_retried_a_few_times_then_dropped_without_the_url_in_the_log()
    {
        var (channel, handler) = Make(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        Assert.Equal(3, handler.Requests.Count);
        Assert.Contains("dropped", _log.All, StringComparison.Ordinal);
        Assert.DoesNotContain("discord.com", _log.All, StringComparison.Ordinal);
        Assert.DoesNotContain("Abc_def", _log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unreachable_target_never_logs_the_url()
    {
        var (channel, _) = Make(_ => throw new HttpRequestException("Connection refused (" + Discord + ")"));
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        Assert.DoesNotContain("Abc_def", _log.All, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rate_limit_waits_as_told_but_at_most_half_a_minute()
    {
        var calls = 0;
        var (channel, handler) = Make(_ =>
        {
            if (calls++ > 0)
            {
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            var r = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromHours(1));
            return r;
        });
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(30)], _waits);
    }

    [Fact]
    public async Task A_stored_url_that_no_longer_passes_the_rules_is_not_used()
    {
        var secrets = new SecretStore(Path.Combine(_dir.Path, "secrets.json"));
        _config.Current.GenericWebhookConfirmedHost = "ntfy.example.test";
        secrets.Set(SecretName.GenericWebhookUrl, "https://ntfy.example.test/jdp");
        _config.Current.GenericWebhookConfirmedHost = "other.example.test"; // admin confirmed another host since
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        var channel = new WebhookChannel(new FakeHttpClientFactory(handler), secrets, _config, _log, (_, _) => Task.CompletedTask);
        await channel.SendAsync(Failed(), new HashSet<Guid>(), CancellationToken.None);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void Markup_in_a_title_stays_text_in_in_app_messages()
    {
        var body = MessageText.Body(Failed("<img src=x onerror=alert(1)>"));
        Assert.DoesNotContain("<", body, StringComparison.Ordinal);
        Assert.DoesNotContain(">", body, StringComparison.Ordinal);
        Assert.Contains("img src=x", body, StringComparison.Ordinal);
    }

    public void Dispose() => _dir.Dispose();
}
