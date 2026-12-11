using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Notifications;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Notifications;

public class ReceiversTests
{
    private static readonly Guid Alice = Guid.NewGuid();
    private static readonly Guid Bob = Guid.NewGuid();
    private static readonly Guid Admin = Guid.NewGuid();

    private static Alert Make(AlertKind kind, params Requester[] requesters) =>
        new(kind, "movie:1", "Film", 2020, null, null, null, requesters, AttentionReason.None, []);

    [Fact]
    public void Ready_goes_to_every_requester_and_the_admins_by_default()
    {
        var to = Receivers.For(Make(AlertKind.Ready, new(Alice, "alice"), new(Bob, "bob")), new PluginConfiguration(), [Admin]);
        Assert.Equal(new HashSet<Guid> { Alice, Bob, Admin }, to);
    }

    [Fact]
    public void Requester_only_leaves_the_admins_out()
    {
        var to = Receivers.For(Make(AlertKind.Ready, new Requester(Alice, "alice")), new PluginConfiguration { NotifyAdmins = false }, [Admin]);
        Assert.Equal(new HashSet<Guid> { Alice }, to);
    }

    [Fact]
    public void Without_a_linked_requester_the_admins_are_told()
    {
        var config = new PluginConfiguration { NotifyAdmins = false };
        Assert.Equal(new HashSet<Guid> { Admin }, Receivers.For(Make(AlertKind.Ready), config, [Admin]));
        Assert.Equal(new HashSet<Guid> { Admin }, Receivers.For(Make(AlertKind.Ready, new Requester(null, "seerr-only")), config, [Admin]));
    }

    [Theory]
    [InlineData(AlertKind.Attention)]
    [InlineData(AlertKind.PendingApproval)]
    public void Admin_alerts_never_reach_the_requester(AlertKind kind)
    {
        Assert.Equal(new HashSet<Guid> { Admin }, Receivers.For(Make(kind, new Requester(Alice, "alice")), new PluginConfiguration(), [Admin]));
    }
}
