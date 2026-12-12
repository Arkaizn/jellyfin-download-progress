using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

/// <summary>Approve targets, with Seerr answers as captured on the test stack (Seerr 3.5).</summary>
public sealed class SeerrTargetsTests : IDisposable
{
    private const string Servers = """[{"id":0,"name":"Sonarr","is4k":false,"isDefault":true,"activeDirectory":"/media/shows","activeProfileId":1,"activeAnimeProfileId":4,"activeAnimeDirectory":"/media/anime-shows"},{"id":1,"name":"Sonarr 4K","is4k":true,"isDefault":true,"activeDirectory":"/media/4k","activeProfileId":5}]""";
    private const string Details = """{"server":{"id":0,"activeDirectory":"/media/shows","activeProfileId":1,"activeAnimeProfileId":4,"activeAnimeDirectory":"/media/anime-shows"},"profiles":[{"id":1,"name":"Any"},{"id":4,"name":"HD-1080p"}],"rootFolders":[{"id":1,"path":"/media/shows"},{"id":2,"path":"/media/anime-shows"}]}""";
    private readonly TempDir _dir = new();
    private readonly TestConfig _config = new();
    private readonly SecretStore _secrets;
    private string _keywords = "[]";
    private string _requestFolder = "null";

    public SeerrTargetsTests()
    {
        _secrets = new SecretStore(Path.Combine(_dir.Path, "s.json"));
        _secrets.Set(SecretName.SeerrApiKey, "seerr-key-0123456789");
        _config.Current.SeerrUrl = "http://seerr:5055";
    }

    public void Dispose() => _dir.Dispose();

    private async Task<ApproveTargets?> Get(TrackedItem item)
    {
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/api/v1/service/sonarr" => FakeHandler.Json(Servers),
            "/api/v1/service/sonarr/0" => FakeHandler.Json(Details),
            "/api/v1/service/radarr" => FakeHandler.Json("[]"),
            "/api/v1/request/3" => FakeHandler.Json($$"""{"id":3,"type":"tv","rootFolder":{{_requestFolder}}}"""),
            "/api/v1/tv/90" => FakeHandler.Json($$"""{"id":90,"keywords":{{_keywords}}}"""),
            _ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound),
        });
        using var http = new ServiceHttp(new FakeHttpClientFactory(handler), _config, _secrets, new CapturingLogger<ServiceHttp>());
        return await new SeerrTargets(http).GetAsync(item, default);
    }

    private static TrackedItem Show() => new() { Key = "tv:9:s1", TmdbId = 90, TvdbId = 9, SeasonNumber = 1, SeerrRequestIds = [3], Step = Step.PendingApproval };

    [Fact]
    public async Task Every_root_folder_of_the_default_non_4k_server_with_the_default_suggested()
    {
        var t = await Get(Show());
        Assert.NotNull(t);
        Assert.Equal(0, t.ServerId);
        Assert.Equal(
            [new ApproveFolder("shows", "/media/shows", 1, "Any", true), new ApproveFolder("anime-shows", "/media/anime-shows", 4, "HD-1080p", false)],
            t.Folders);
    }

    [Fact]
    public async Task Every_profile_of_the_server_can_be_picked()
    {
        var t = await Get(Show());
        Assert.Equal([new ApproveProfile(1, "Any"), new ApproveProfile(4, "HD-1080p")], t!.Profiles);
    }

    [Fact]
    public async Task A_folder_alone_takes_its_default_profile_and_a_picked_profile_wins()
    {
        var t = await Get(Show());
        Assert.Equal(new ApproveChoice(0, "/media/anime-shows", 4), SeerrTargets.Choose(t, "/media/anime-shows", null).Choice);
        Assert.Equal(new ApproveChoice(0, "/media/anime-shows", 1), SeerrTargets.Choose(t, "/media/anime-shows", 1).Choice);
        Assert.Equal(new ApproveChoice(0, "/media/shows", 4), SeerrTargets.Choose(t, "/media/shows", 4).Choice);
    }

    [Theory]
    [InlineData("/media/elsewhere", null, "That folder is no longer offered by Seerr. Open the dialog again.")]
    [InlineData("/media/shows", 9, "That quality profile is no longer offered by Seerr. Open the dialog again.")]
    public async Task A_folder_or_profile_seerr_no_longer_offers_is_refused(string folder, int? profile, string error)
    {
        var t = await Get(Show());
        var (choice, message) = SeerrTargets.Choose(t, folder, profile);
        Assert.Null(choice);
        Assert.Equal(error, message);
    }

    [Fact]
    public async Task Anime_suggests_the_anime_folder()
    {
        _keywords = """[{"id":210024,"name":"anime"}]""";
        var t = await Get(Show());
        Assert.True(t!.Folders.Single(f => f.Path == "/media/anime-shows").Suggested);
        Assert.False(t.Folders.Single(f => f.Path == "/media/shows").Suggested);
    }

    [Fact]
    public async Task A_folder_the_request_already_names_is_the_suggestion()
    {
        _requestFolder = "\"/media/anime-shows\"";
        var t = await Get(Show());
        Assert.Equal("/media/anime-shows", t!.Folders.Single(f => f.Suggested).Path);
    }

    [Fact]
    public async Task No_server_for_the_kind_gives_no_targets()
        => Assert.Null(await Get(new TrackedItem { Key = "movie:1", IsMovie = true, TmdbId = 1, SeerrRequestIds = [3] }));

    [Theory]
    [InlineData("/media/anime-shows", "anime-shows")]
    [InlineData("/media/shows/", "shows")]
    [InlineData("D:\\Media\\Films", "Films")]
    public void Folder_name_is_the_last_part_of_the_path(string path, string name) => Assert.Equal(name, SeerrTargets.NameOf(path));
}
