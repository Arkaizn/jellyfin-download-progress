using System.Net;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

/// <summary>"Add to Radarr/Sonarr" (decision 43): each Seerr request is deleted and made again for the same user, seasons and 4K flag.</summary>
public sealed class SeerrResendTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TestConfig _config = new();
    private readonly SecretStore _secrets;
    private readonly CapturingLogger<ServiceHttp> _log = new();
    private readonly List<string> _writes = [];
    private readonly List<JsonElement> _posted = [];
    private string _request = """{"id":11,"type":"movie","is4k":false,"requestedBy":{"id":2},"seasons":[]}""";
    private int _newStatus = 2;
    private bool _refuse;
    private int _nextId = 98;
    private readonly Dictionary<string, string> _requests = [];

    public SeerrResendTests()
    {
        _secrets = new SecretStore(Path.Combine(_dir.Path, "s.json"));
        _secrets.Set(SecretName.SeerrApiKey, "seerr-key-0123456789");
        _config.Current.SeerrUrl = "http://seerr:5055";
    }

    public void Dispose() => _dir.Dispose();

    private HttpResponseMessage Answer(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        if (r.Method == HttpMethod.Get)
        {
            if (path.StartsWith("/api/v1/request/9", StringComparison.Ordinal))
            {
                return FakeHandler.Json(path.EndsWith('8') ? """{"id":98,"status":4}""" : """{"id":99,"status":2}""");
            }

            return path.StartsWith("/api/v1/request/", StringComparison.Ordinal)
                ? FakeHandler.Json(_requests.TryGetValue(path, out var one) ? one : _request)
                : FakeHandler.Json("""{"mediaInfo":{"id":44,"requests":[]}}""");
        }

        _writes.Add($"{r.Method} {path}");
        if (r.Method == HttpMethod.Post && path == "/api/v1/request")
        {
            _posted.Add(JsonDocument.Parse(r.Content!.ReadAsStringAsync().Result).RootElement.Clone());
            return _refuse
                ? FakeHandler.Json("""{"message":"Quota exceeded"}""", HttpStatusCode.Forbidden)
                : FakeHandler.Json($$"""{"id":{{_nextId++}},"status":{{_newStatus}}}""");
        }

        return new HttpResponseMessage(HttpStatusCode.OK);
    }

    private async Task<ActionResult> Run(TrackedItem item, ApproveChoice? target, params int[] ids)
    {
        var handler = new FakeHandler(Answer);
        using var http = new ServiceHttp(new FakeHttpClientFactory(handler), _config, _secrets, _log);
        return await new SeerrResend(http, new TitleRemoval(http, _log), _log, TimeSpan.Zero).SendAgainAsync(item, ids.Length > 0 ? ids : item.SeerrRequestIds, target, default);
    }

    private static TrackedItem Film() => new()
    {
        Key = "movie:1", IsMovie = true, TmdbId = 1, Step = Step.Approved, Attention = AttentionReason.NotInArr, SeerrRequestIds = [11],
    };

    private static TrackedItem Season() => new()
    {
        Key = "tv:9:s1", TvdbId = 9, TmdbId = 90, SeasonNumber = 1, Step = Step.Approved, Attention = AttentionReason.NotInArr, SeerrRequestIds = [11],
    };

    [Fact]
    public async Task Film_old_request_goes_first_then_the_same_user_requests_it_again_into_the_chosen_folder()
    {
        var result = await Run(Film(), new ApproveChoice(0, "/media/anime-movies", 4));
        Assert.True(result.Ok);
        Assert.Equal("Sent to Radarr.", result.Message);
        Assert.Equal(["DELETE /api/v1/request/11", "DELETE /api/v1/media/44", "POST /api/v1/request"], _writes);
        var body = Assert.Single(_posted);
        Assert.Equal("movie", body.GetProperty("mediaType").GetString());
        Assert.Equal(1, body.GetProperty("mediaId").GetInt32());
        Assert.Equal(2, body.GetProperty("userId").GetInt32());
        Assert.Equal("/media/anime-movies", body.GetProperty("rootFolder").GetString());
        Assert.Equal(4, body.GetProperty("profileId").GetInt32());
        Assert.Equal(0, body.GetProperty("serverId").GetInt32());
        Assert.False(body.TryGetProperty("is4k", out _));
    }

    [Fact]
    public async Task Season_request_keeps_all_its_seasons_and_a_pending_new_request_is_approved()
    {
        _request = """{"id":11,"type":"tv","requestedBy":{"id":3},"seasons":[{"seasonNumber":1},{"seasonNumber":2}]}""";
        _newStatus = 1;
        var result = await Run(Season(), null);
        Assert.True(result.Ok);
        Assert.Equal("Sent to Sonarr.", result.Message);
        Assert.Equal(["DELETE /api/v1/request/11", "DELETE /api/v1/media/44", "POST /api/v1/request", "POST /api/v1/request/98/approve"], _writes);
        var body = Assert.Single(_posted);
        Assert.Equal([1, 2], body.GetProperty("seasons").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal(3, body.GetProperty("userId").GetInt32());
        Assert.False(body.TryGetProperty("rootFolder", out _));
    }

    [Fact]
    public async Task Requests_of_one_user_become_one_request_with_all_their_seasons()
    {
        _requests["/api/v1/request/11"] = """{"id":11,"type":"tv","requestedBy":{"id":3},"seasons":[{"seasonNumber":2}]}""";
        _requests["/api/v1/request/12"] = """{"id":12,"type":"tv","requestedBy":{"id":3},"seasons":[{"seasonNumber":1}]}""";
        await Run(Season(), null, 11, 12);
        Assert.Equal(["DELETE /api/v1/request/11", "DELETE /api/v1/request/12", "DELETE /api/v1/media/44", "POST /api/v1/request"], _writes);
        Assert.Equal([1, 2], Assert.Single(_posted).GetProperty("seasons").EnumerateArray().Select(x => x.GetInt32()));
    }

    [Fact]
    public async Task Requests_of_two_users_are_two_requests_and_a_failed_one_is_retried()
    {
        _requests["/api/v1/request/11"] = """{"id":11,"type":"tv","requestedBy":{"id":3},"seasons":[{"seasonNumber":1}]}""";
        _requests["/api/v1/request/12"] = """{"id":12,"type":"tv","requestedBy":{"id":4},"seasons":[{"seasonNumber":2}]}""";
        var result = await Run(Season(), null, 11, 12);
        Assert.True(result.Ok);
        Assert.Equal(["DELETE /api/v1/request/11", "DELETE /api/v1/request/12", "DELETE /api/v1/media/44", "POST /api/v1/request", "POST /api/v1/request", "POST /api/v1/request/98/retry"], _writes);
        Assert.Equal([3, 4], _posted.Select(p => p.GetProperty("userId").GetInt32()));
    }

    [Fact]
    public async Task A_4k_request_stays_4k_and_keeps_seerrs_4k_defaults()
    {
        _request = """{"id":11,"type":"movie","is4k":true,"requestedBy":{"id":2}}""";
        await Run(Film(), new ApproveChoice(0, "/media/movies", 4));
        var body = Assert.Single(_posted);
        Assert.True(body.GetProperty("is4k").GetBoolean());
        Assert.False(body.TryGetProperty("rootFolder", out _));
        Assert.False(body.TryGetProperty("profileId", out _));
    }

    [Fact]
    public async Task A_refused_new_request_says_the_old_one_is_gone()
    {
        _refuse = true;
        var result = await Run(Film(), null);
        Assert.False(result.Ok);
        Assert.StartsWith("The old Seerr request was removed, but Seerr did not take the new one (", result.Message, StringComparison.Ordinal);
        Assert.EndsWith("Request the title again in Seerr.", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Never_writes_to_radarr_or_sonarr()
    {
        await Run(Film(), new ApproveChoice(0, "/media/movies", 4));
        Assert.All(_writes, w => Assert.Contains("/api/v1/", w, StringComparison.Ordinal));
    }
}
