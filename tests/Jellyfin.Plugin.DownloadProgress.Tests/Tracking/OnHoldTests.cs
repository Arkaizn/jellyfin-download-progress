using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Tracking;

public class OnHoldTests
{
    [Fact]
    public void A_title_on_hold_shows_as_on_hold_without_a_retry_date()
    {
        var item = new TrackedItem { Key = "movie:1", IsMovie = true, Step = Step.WaitingForRelease, RetryAt = AdminActions.OnHoldUntil };
        var card = Projection.Card(item, Guid.Empty, isAdmin: true);
        Assert.True(card.OnHold);
        Assert.Null(card.RetryAt);
        Assert.Equal("Waiting", card.Tab);
    }

    [Fact]
    public void A_title_waiting_for_a_date_keeps_its_retry_date()
    {
        var at = new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);
        var card = Projection.Card(new TrackedItem { Key = "movie:2", IsMovie = true, Step = Step.WaitingForRelease, RetryAt = at }, Guid.Empty, isAdmin: true);
        Assert.False(card.OnHold);
        Assert.Equal(at, card.RetryAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    public void On_hold_and_three_months_are_allowed(int days) => Assert.Contains(days, AdminActions.WaitingDays);
}
