using System.Net;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

/// <summary>"Remove request" / "Remove from Radarr/Sonarr" against fake services: files and monitoring are never touched.</summary>
public sealed class TitleRemovalTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly TestConfig _config = new();
    private readonly SecretStore _secrets;
    private readonly CapturingLogger<ServiceHttp> _log = new();
    private bool _movieHasFile;
    private string _episodes = """[{"seasonNumber":1,"hasFile":false},{"seasonNumber":2,"hasFile":false}]""";

    public TitleRemovalTests()
    {
        _secrets = new SecretStore(Path.Combine(_dir.Path, "s.json"));
        _secrets.Set(SecretName.SeerrApiKey, "seerr-key-0123456789");
        _secrets.Set(SecretName.RadarrApiKey, "radarr-key-0123456789");
        _secrets.Set(SecretName.SonarrApiKey, "sonarr-key-0123456789");
        _config.Current.SeerrUrl = "http://seerr:5055";
        _config.Current.RadarrUrl = "http://radarr:7878";
        _config.Current.SonarrUrl = "http://sonarr:8989";
    }

    public void Dispose() => _dir.Dispose();

    private HttpResponseMessage Answer(HttpRequestMessage r)
    {
        var path = r.RequestUri!.AbsolutePath;
        if (r.Method == HttpMethod.Get && path == "/api/v3/movie/7")
        {
            return FakeHandler.Json($$"""{"id":7,"hasFile":{{(_movieHasFile ? "true" : "false")}},"monitored":true}""");
        }

        if (r.Method == HttpMethod.Get && path == "/api/v3/episode")
        {
            return FakeHandler.Json(_episodes);
        }

        if (r.Method == HttpMethod.Get && path.StartsWith("/api/v1/", StringComparison.Ordinal))
        {
            return FakeHandler.Json("""{"mediaInfo":{"id":44,"requests":[]}}""");
        }

        return new HttpResponseMessage(HttpStatusCode.OK);
    }

    private (TitleRemoval Removal, FakeHandler Handler, ServiceHttp Http) Create()
    {
        var handler = new FakeHandler(Answer);
        var http = new ServiceHttp(new FakeHttpClientFactory(handler), _config, _secrets, _log);
        return (new TitleRemoval(http, _log), handler, http);
    }

    private static string[] Writes(FakeHandler h) => h.Requests
        .Where(r => r.Method != HttpMethod.Get)
        .Select(r => $"{r.Method} {r.RequestUri!.AbsolutePath}{r.RequestUri.Query}")
        .ToArray();

    private static TrackedItem Film(AttentionReason attention = AttentionReason.Missing) => new()
    {
        Key = "movie:1", IsMovie = true, TmdbId = 1, ArrId = 7, Step = Step.Searching, Attention = attention, SeerrRequestIds = [11],
    };

    private static TrackedItem Season(int n, int? arrId = 3, params int[] requests) => new()
    {
        Key = $"tv:9:s{n}", TvdbId = 9, TmdbId = 90, SeasonNumber = n, ArrId = arrId, Step = Step.Searching, Attention = AttentionReason.NoReleaseFound, SeerrRequestIds = [.. requests],
    };

    [Fact]
    public async Task Film_without_files_loses_radarr_entry_then_seerr_request_and_never_files_or_monitoring()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var r = await removal.RemoveAsync(Film(), [], null, default);
            Assert.True(r.Ok, r.Message);
            Assert.Equal(
                ["DELETE /api/v3/movie/7?deleteFiles=false&addImportExclusion=false", "DELETE /api/v1/request/11", "DELETE /api/v1/media/44"],
                Writes(h));
            Assert.DoesNotContain(h.Requests, x => x.Method == HttpMethod.Put);
        }
    }

    [Fact]
    public async Task Film_with_a_file_changes_nothing_and_says_why()
    {
        _movieHasFile = true;
        var (removal, h, http) = Create();
        using (http)
        {
            var r = await removal.RemoveAsync(Film(AttentionReason.NotMonitored), [], null, default);
            Assert.False(r.Ok);
            Assert.Equal("Can't delete, there are already downloaded files.", r.Message);
            Assert.Empty(Writes(h));
        }
    }

    [Fact]
    public async Task Season_of_a_series_with_files_in_another_season_changes_nothing()
    {
        _episodes = """[{"seasonNumber":1,"hasFile":true},{"seasonNumber":2,"hasFile":false}]""";
        var (removal, h, http) = Create();
        using (http)
        {
            var r = await removal.RemoveAsync(Season(2, 3, 21), [], null, default);
            Assert.Equal(TitleRemoval.FilesError, r.Message);
            Assert.Empty(Writes(h));
        }
    }

    [Fact]
    public async Task Season_whose_show_has_other_seasons_on_their_way_changes_nothing()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var other = Season(1, 3, 20);
            other.Step = Step.Downloading;
            other.Attention = AttentionReason.None;
            var r = await removal.RemoveAsync(Season(2, 3, 21), [other], null, default);
            Assert.Equal(TitleRemoval.OtherSeasonsError, r.Message);
            Assert.Empty(Writes(h));
        }
    }

    [Fact]
    public async Task Season_without_files_and_alone_deletes_the_series_entry_without_files()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var r = await removal.RemoveAsync(Season(2, 3, 21), [], null, default);
            Assert.True(r.Ok, r.Message);
            Assert.Equal("DELETE /api/v3/series/3?deleteFiles=false&addImportListExclusion=false", Writes(h)[0]);
            Assert.Contains("DELETE /api/v1/request/21", Writes(h));
        }
    }

    [Fact]
    public async Task Only_in_seerr_deletes_only_the_seerr_request()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var item = Film(AttentionReason.NotInArr);
            item.ArrId = null;
            var r = await removal.RemoveAsync(item, [], null, default);
            Assert.True(r.Ok, r.Message);
            Assert.Equal(["DELETE /api/v1/request/11", "DELETE /api/v1/media/44"], Writes(h));
            Assert.DoesNotContain(h.Requests, x => x.RequestUri!.Host is "radarr" or "sonarr");
        }
    }

    [Fact]
    public async Task Title_only_in_radarr_loses_only_its_radarr_entry()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var item = Film();
            item.ArrOnly = true;
            item.SeerrRequestIds = [];
            var r = await removal.RemoveAsync(item, [], null, default);
            Assert.True(r.Ok, r.Message);
            Assert.Equal(["DELETE /api/v3/movie/7?deleteFiles=false&addImportExclusion=false"], Writes(h));
        }
    }

    [Fact]
    public async Task A_running_download_is_refused_before_any_call()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var item = Film();
            item.Downloads = [new DownloadRef("x", null, null, [1], null, null, null, "x")];
            Assert.False((await removal.RemoveAsync(item, [], null, default)).Ok);
            Assert.Empty(h.Requests);
        }
    }

    [Fact]
    public async Task Radarr_unreachable_during_the_check_deletes_nothing()
    {
        var handler = new FakeHandler(r => r.RequestUri!.Host == "radarr" ? new HttpResponseMessage(HttpStatusCode.BadGateway) : new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new ServiceHttp(new FakeHttpClientFactory(handler), _config, _secrets, _log);
        await Assert.ThrowsAsync<ServiceException>(() => new TitleRemoval(http, _log).RemoveAsync(Film(), [], null, default));
        Assert.Empty(Writes(handler));
    }

    [Fact]
    public async Task Seasons_removed_together_delete_their_series_once()
    {
        var (removal, h, http) = Create();
        using (http)
        {
            var series = new HashSet<int>();
            Assert.True((await removal.RemoveAsync(Season(1, 3, 30), [], series, default)).Ok);
            Assert.True((await removal.RemoveAsync(Season(2, 3, 30), [], series, default)).Ok);
            Assert.Single(Writes(h), w => w.StartsWith("DELETE /api/v3/series/3", StringComparison.Ordinal));
        }
    }
}
