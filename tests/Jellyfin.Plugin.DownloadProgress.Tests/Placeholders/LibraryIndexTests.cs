using Jellyfin.Plugin.DownloadProgress.Placeholders;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Placeholders;

public class LibraryIndexTests
{
    [Theory]
    [InlineData(3, null, new[] { 3 })]
    [InlineData(3, 3, new[] { 3 })]
    [InlineData(3, 4, new[] { 3, 4 })] // a double episode file: IndexNumber 3, IndexNumberEnd 4
    [InlineData(1, 3, new[] { 1, 2, 3 })]
    [InlineData(5, 2, new[] { 5 })] // nonsense end: only the first
    public void An_episode_item_counts_every_episode_it_holds(int number, int? end, int[] expected)
        => Assert.Equal(expected, LibraryIndex.EpisodeNumbers(number, end));
}
