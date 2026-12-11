using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using Jellyfin.Plugin.DownloadProgress.Notifications;
using Jellyfin.Plugin.DownloadProgress.Tests.Support;
using Jellyfin.Plugin.DownloadProgress.Tracking;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.DownloadProgress.Tests.Notifications;

public sealed class WebPushTests : IDisposable
{
    // RFC 8291, section 5 and appendix A.
    private const string AsPublic = "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8";
    private const string AsPrivate = "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw";
    private const string UaPublic = "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4";
    private const string Salt = "DGv6ra1nlYgDCS1FRnbzlw";
    private const string AuthSecret = "BTBZMqHH6r4Tts7J_aSIgg";
    private const string Expected = // the request body of section 5
        "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27ml"
        + "mlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPT"
        + "pK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN";

    private const string Fcm = "https://fcm.googleapis.com/fcm/send/abcDEF123:APA91bHxyz";
    private readonly TempDir _dir = new();

    private static byte[] B(string s) => WebPushCrypto.FromB64(s)!;

    [Fact]
    public void Encryption_matches_the_rfc_example()
    {
        var pub = B(AsPublic);
        using var asKey = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            D = B(AsPrivate),
            Q = new ECPoint { X = pub[1..33], Y = pub[33..] },
        });
        var body = WebPushCrypto.Encrypt(Encoding.ASCII.GetBytes("When I grow up, I want to be a watermelon"), B(UaPublic), B(AuthSecret), asKey, B(Salt));
        Assert.Equal(Expected, WebPushCrypto.B64(body));
    }

    [Fact]
    public void Vapid_token_is_signed_by_the_server_key_for_the_push_service()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var header = WebPushCrypto.VapidAuthorization(key, "https://fcm.googleapis.com", "mailto:webpush@example.com", DateTimeOffset.UnixEpoch.AddHours(1));
        var token = header["vapid t=".Length..header.IndexOf(',', StringComparison.Ordinal)];
        var parts = token.Split('.');
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), B(parts[2]), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        using var claims = JsonDocument.Parse(B(parts[1]));
        Assert.Equal("https://fcm.googleapis.com", claims.RootElement.GetProperty("aud").GetString());
        Assert.Equal(3600, claims.RootElement.GetProperty("exp").GetInt64());
        Assert.EndsWith("k=" + WebPushCrypto.B64(WebPushCrypto.PublicKey(key)), header, StringComparison.Ordinal);
    }

    [Fact]
    public void Vapid_token_leaves_the_contact_out_when_none_is_given()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var header = WebPushCrypto.VapidAuthorization(key, "https://updates.push.services.mozilla.com", null, DateTimeOffset.UnixEpoch.AddHours(1));
        var token = header["vapid t=".Length..header.IndexOf(',', StringComparison.Ordinal)];
        using var claims = JsonDocument.Parse(B(token.Split('.')[1]));
        Assert.False(claims.RootElement.TryGetProperty("sub", out _));
    }

    [Theory]
    [InlineData("https://web.push.apple.com/abc", true)]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/abc", false)]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=abc", false)]
    public void Only_apple_gets_a_contact(string endpoint, bool apple)
    {
        Assert.Equal(apple ? WebPushChannel.AppleContact : null, WebPushChannel.ContactFor(new Uri(endpoint)));
    }

    [Theory]
    [InlineData(Fcm, true)]
    [InlineData("https://updates.push.services.mozilla.com/wpush/v2/gAAAAA", true)]
    [InlineData("https://web.push.apple.com/QGuQyavXutnMH", true)]
    [InlineData("https://wns2-db5p.notify.windows.com/w/?token=BQYAAAB", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/x", false)]
    [InlineData("https://fcm.googleapis.com:8443/fcm/send/x", false)]
    [InlineData("https://push.apple.com.evil.test/x", false)]
    [InlineData("https://evilpush.apple.com/x", false)]
    [InlineData("https://notify.windows.com/x", false)]
    [InlineData("https://user@fcm.googleapis.com/x", false)]
    [InlineData("https://169.254.169.254/latest", false)]
    [InlineData("https://jellyfin.local/x", false)]
    [InlineData("", false)]
    public void Only_known_push_services_are_accepted(string endpoint, bool allowed)
    {
        Assert.Equal(allowed, PushEndpoints.IsAllowed(endpoint, out _));
    }

    [Fact]
    public void Payload_has_title_text_and_a_relative_link_only()
    {
        var id = Guid.NewGuid();
        var alert = new Alert(AlertKind.Ready, "movie:1", "Film <b>", 2020, null, "https://image.tmdb.org/t/p/w342/p.jpg", id, [new Requester(Guid.NewGuid(), "alice")], AttentionReason.None, []);
        using var doc = JsonDocument.Parse(WebPushChannel.Payload(alert));
        Assert.Equal(["body", "path", "tag", "title"], doc.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal($"web/#/details?id={id:N}", doc.RootElement.GetProperty("path").GetString());
        Assert.DoesNotContain("alice", doc.RootElement.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("<", doc.RootElement.GetProperty("body").GetString(), StringComparison.Ordinal);
    }

    private (WebPushChannel Channel, FakeHandler Handler, PushSubscriptions Subs, Guid User) Make(HttpStatusCode status)
    {
        var subs = new PushSubscriptions(Path.Combine(_dir.Path, "subs.json"), NullLogger<PushSubscriptions>.Instance);
        using var browser = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var user = Guid.NewGuid();
        subs.Add(new PushSubscription(user, Fcm, WebPushCrypto.B64(WebPushCrypto.PublicKey(browser)), WebPushCrypto.B64(RandomNumberGenerator.GetBytes(16)), DateTimeOffset.UnixEpoch));
        var handler = new FakeHandler(_ => new HttpResponseMessage(status));
        var vapid = new VapidKeys(new SecretStore(Path.Combine(_dir.Path, "secrets.json")));
        var channel = new WebPushChannel(new FakeHttpClientFactory(handler), subs, vapid, TimeProvider.System, NullLogger<WebPushChannel>.Instance);
        return (channel, handler, subs, user);
    }

    private static Alert Ready() => new(AlertKind.Ready, "movie:1", "Film", 2020, null, null, Guid.NewGuid(), [], AttentionReason.None, []);

    [Fact]
    public async Task Sends_an_encrypted_message_with_vapid_to_the_users_browsers_only()
    {
        var (channel, handler, _, user) = Make(HttpStatusCode.Created);
        await channel.SendAsync(Ready(), new HashSet<Guid> { Guid.NewGuid() }, CancellationToken.None);
        Assert.Empty(handler.Requests);
        await channel.SendAsync(Ready(), new HashSet<Guid> { user }, CancellationToken.None);
        var r = Assert.Single(handler.Requests);
        Assert.Equal(Fcm, r.RequestUri!.ToString());
        Assert.StartsWith("vapid t=", r.Headers.GetValues("Authorization").Single(), StringComparison.Ordinal);
        Assert.Equal("aes128gcm", Assert.Single(r.Content!.Headers.ContentEncoding));
    }

    [Theory]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task A_subscription_the_push_service_no_longer_knows_is_dropped(HttpStatusCode status)
    {
        var (channel, handler, subs, user) = Make(status);
        await channel.SendAsync(Ready(), new HashSet<Guid> { user }, CancellationToken.None);
        Assert.False(subs.Has(user, Fcm));
        await channel.SendAsync(Ready(), new HashSet<Guid> { user }, CancellationToken.None);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public void The_vapid_key_survives_a_restart()
    {
        var store = new SecretStore(Path.Combine(_dir.Path, "secrets.json"));
        using var a = new VapidKeys(store);
        using var b = new VapidKeys(new SecretStore(Path.Combine(_dir.Path, "secrets.json")));
        Assert.Equal(a.PublicKey, b.PublicKey);
        Assert.Equal(87, a.PublicKey.Length);
    }

    [Fact]
    public void A_browser_moves_to_whoever_signed_in_last_and_each_user_keeps_at_most_ten()
    {
        var subs = new PushSubscriptions((string?)null, NullLogger<PushSubscriptions>.Instance);
        var alice = Guid.NewGuid();
        var bob = Guid.NewGuid();
        subs.Add(new PushSubscription(alice, Fcm, "k", "a", DateTimeOffset.UnixEpoch));
        subs.Add(new PushSubscription(bob, Fcm, "k", "a", DateTimeOffset.UnixEpoch.AddDays(1)));
        Assert.False(subs.Has(alice, Fcm));
        Assert.True(subs.Has(bob, Fcm));
        for (var i = 0; i < 12; i++)
        {
            subs.Add(new PushSubscription(alice, Fcm + i, "k", "a", DateTimeOffset.UnixEpoch.AddMinutes(i)));
        }

        Assert.Equal(10, subs.For(new HashSet<Guid> { alice }).Count);
        Assert.True(subs.Has(alice, Fcm + 11));
        Assert.False(subs.Has(alice, Fcm + 0));
    }

    public void Dispose() => _dir.Dispose();
}
