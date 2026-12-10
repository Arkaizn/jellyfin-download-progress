using System.Net;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public sealed class PlaceholderWriterTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly string _root;
    private readonly string _library;
    private readonly PlaceholderMarker _marker;
    private readonly PlaceholderWriter _writer;

    public PlaceholderWriterTests()
    {
        _root = Path.Combine(_dir.Path, "placeholders");
        _library = Path.Combine(_root, "movies");
        Directory.CreateDirectory(_library);
        _marker = new PlaceholderMarker(new SecretStore(Path.Combine(_dir.Path, "secrets.json")));
        var http = new FakeHttpClientFactory(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        _writer = new PlaceholderWriter(_marker, http, NullLogger<PlaceholderWriter>.Instance);
    }

    public void Dispose() => _dir.Dispose();

    private static TrackedItem Film(string title = "Tears of Steel") => new()
    {
        Key = "movie:133701", IsMovie = true, Title = title, Year = 2012, Overview = "A <b>plot</b> & more",
    };

    [Fact]
    public async Task Film_placeholder_has_clip_locked_nfo_without_ids_and_a_verified_marker()
    {
        var folder = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        Assert.Equal(Path.Combine(_library, "Tears of Steel (2012)"), folder);
        Assert.True(new FileInfo(Path.Combine(folder!, "Tears of Steel (2012).mp4")).Length > 1000);
        var nfo = File.ReadAllText(Path.Combine(folder!, "Tears of Steel (2012).nfo"));
        Assert.Contains("<lockdata>true</lockdata>", nfo, StringComparison.Ordinal);
        Assert.Contains("A &lt;b&gt;plot&lt;/b&gt; &amp; more", nfo, StringComparison.Ordinal);
        Assert.DoesNotContain("uniqueid", nfo, StringComparison.Ordinal);
        Assert.DoesNotContain("tmdb", nfo, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("movie:133701", _marker.Verify(_root, folder!));
    }

    [Fact]
    public async Task Delete_removes_a_verified_placeholder_completely()
    {
        var folder = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        var result = _writer.Delete(_root, folder!);
        Assert.True(result.Deleted);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public void Folder_without_a_marker_is_never_deleted()
    {
        var real = Path.Combine(_library, "Real Film (2020)");
        Directory.CreateDirectory(real);
        File.WriteAllText(Path.Combine(real, "Real Film (2020).mkv"), "real");
        var result = _writer.Delete(_root, real);
        Assert.False(result.Deleted);
        Assert.True(File.Exists(Path.Combine(real, "Real Film (2020).mkv")));
    }

    [Fact]
    public async Task A_copied_marker_does_not_verify_in_another_folder()
    {
        var folder = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        var other = Path.Combine(_library, "Other (2001)");
        Directory.CreateDirectory(other);
        File.Copy(Path.Combine(folder!, PlaceholderMarker.FileName), Path.Combine(other, PlaceholderMarker.FileName));
        File.WriteAllText(Path.Combine(other, "Other (2001).mp4"), "x");
        Assert.Null(_marker.Verify(_root, other));
        Assert.False(_writer.Delete(_root, other).Deleted);
        Assert.True(File.Exists(Path.Combine(other, "Other (2001).mp4")));
    }

    [Fact]
    public async Task A_hand_made_marker_with_another_install_key_does_not_verify()
    {
        var folder = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        var foreign = new PlaceholderMarker(new SecretStore(Path.Combine(_dir.Path, "other-secrets.json")));
        foreign.Write(_root, folder!, "movie:133701");
        Assert.Null(_marker.Verify(_root, folder!));
    }

    [Fact]
    public async Task Unknown_files_are_kept_and_reported()
    {
        var folder = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        var stranger = Path.Combine(folder!, "keep-me.mkv");
        File.WriteAllText(stranger, "someone else's file");
        var result = _writer.Delete(_root, folder!);
        Assert.False(result.Deleted);
        Assert.Equal([stranger], result.Unknown);
        Assert.True(File.Exists(stranger));
        Assert.Equal("movie:133701", _marker.Verify(_root, folder!)); // still recognisable for a later cleanup
    }

    [Fact]
    public void Nothing_outside_the_root_is_touched()
    {
        var outside = Path.Combine(_dir.Path, "media");
        Directory.CreateDirectory(outside);
        Assert.False(_writer.Delete(_root, outside).Deleted);
        Assert.False(_writer.Delete(_root, _root).Deleted);
        Assert.True(Directory.Exists(outside));
    }

    [Fact]
    public async Task Season_placeholder_lives_in_a_series_folder_that_goes_with_its_last_season()
    {
        var shows = Path.Combine(_root, "shows");
        var s1 = new TrackedItem { Key = "tv:170551:s1", IsMovie = false, Title = "Pioneer One", Year = 2010, TvdbId = 170551, SeasonNumber = 1 };
        var s2 = new TrackedItem { Key = "tv:170551:s2", IsMovie = false, Title = "Pioneer One", Year = 2010, TvdbId = 170551, SeasonNumber = 2 };
        var f1 = await _writer.WriteAsync(_root, shows, s1, CancellationToken.None);
        var f2 = await _writer.WriteAsync(_root, shows, s2, CancellationToken.None);
        var series = Path.Combine(shows, "Pioneer One (2010)");
        Assert.Equal(Path.Combine(series, "Season 01"), f1);
        Assert.True(File.Exists(Path.Combine(series, "tvshow.nfo")));
        Assert.True(File.Exists(Path.Combine(f1!, "Pioneer One (2010) S01E01.mp4")));

        Assert.True(_writer.Delete(_root, f1!).Deleted);
        Assert.True(Directory.Exists(series));
        Assert.True(_writer.Delete(_root, f2!).Deleted);
        Assert.False(Directory.Exists(series));
    }

    [Fact]
    public async Task Writing_twice_is_harmless_and_a_foreign_folder_with_that_name_is_left_alone()
    {
        var first = await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None);
        Assert.Equal(first, await _writer.WriteAsync(_root, _library, Film(), CancellationToken.None));

        var taken = Path.Combine(_library, "Sintel (2012)");
        Directory.CreateDirectory(taken);
        File.WriteAllText(Path.Combine(taken, "movie.mkv"), "real");
        Assert.Null(await _writer.WriteAsync(_root, _library, Film("Sintel"), CancellationToken.None));
    }

    [Theory]
    [InlineData("Star Wars: Episode IV", "Star Wars Episode IV")]
    [InlineData("../../etc/passwd", "etc passwd")]
    [InlineData("AC/DC", "AC DC")]
    [InlineData("...", "Untitled")]
    [InlineData("What?", "What")]
    public void Names_are_safe(string title, string expected) => Assert.Equal(expected, PlaceholderLayout.SafeName(title));

    [Fact]
    public void Cleanup_candidates_are_season_folders_and_title_folders()
    {
        Directory.CreateDirectory(Path.Combine(_root, "shows", "Show (2010)", "Season 01"));
        Directory.CreateDirectory(Path.Combine(_root, "movies", "Film (2012)"));
        var c = CleanupTask.Candidates(_root).Select(p => Path.GetRelativePath(_root, p)).ToList();
        Assert.Contains(Path.Combine("shows", "Show (2010)", "Season 01"), c);
        Assert.Contains(Path.Combine("movies", "Film (2012)"), c);
        Assert.DoesNotContain(Path.Combine("shows", "Show (2010)"), c);
    }
}
