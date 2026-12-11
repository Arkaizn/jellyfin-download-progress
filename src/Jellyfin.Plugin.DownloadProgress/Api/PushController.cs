using System.Net.Mime;
using System.Security.Claims;
using Jellyfin.Plugin.DownloadProgress.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>
/// Web push opt-in for the signed-in user. The endpoint a browser hands over must belong to a known push service
/// (<see cref="PushEndpoints"/>); it is never sent back. Endpoints travel in request bodies, never in URLs.
/// </summary>
[ApiController]
[Route("DownloadProgress/Push")]
[Authorize]
[Produces(MediaTypeNames.Application.Json)]
public class PushController : ControllerBase
{
    private readonly PushSubscriptions _subscriptions;
    private readonly VapidKeys _vapid;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new instance of the <see cref="PushController"/> class.</summary>
    /// <param name="subscriptions">Subscriptions.</param>
    /// <param name="vapid">VAPID keys.</param>
    /// <param name="time">Clock.</param>
    public PushController(PushSubscriptions subscriptions, VapidKeys vapid, TimeProvider time)
    {
        _subscriptions = subscriptions;
        _vapid = vapid;
        _time = time;
    }

    /// <summary>Gets the server's public key browsers subscribe with.</summary>
    /// <returns>The key.</returns>
    [HttpGet("Key")]
    public ActionResult<object> Key() => new { PublicKey = _vapid.PublicKey };

    /// <summary>Registers this browser for the signed-in user.</summary>
    /// <param name="body">Subscription as the browser reports it.</param>
    /// <returns>Done, or 400 for an unknown push service or bad keys.</returns>
    [HttpPost("Subscribe")]
    public ActionResult<object> Subscribe([FromBody] PushSubscriptionDto body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (Me() is not { } me)
        {
            return Forbid();
        }

        if (!PushEndpoints.IsAllowed(body.Endpoint, out _))
        {
            return Error("This browser's push service is not supported.");
        }

        if (WebPushCrypto.FromB64(body.P256dh) is not { Length: 65 } || WebPushCrypto.FromB64(body.Auth) is not { Length: 16 })
        {
            return Error("The subscription keys are not valid.");
        }

        _subscriptions.Add(new PushSubscription(me, body.Endpoint!, body.P256dh!, body.Auth!, _time.GetUtcNow()));
        return new { Ok = true };
    }

    /// <summary>Unregisters this browser.</summary>
    /// <param name="body">Endpoint.</param>
    /// <returns>Done.</returns>
    [HttpPost("Unsubscribe")]
    public ActionResult<object> Unsubscribe([FromBody] PushSubscriptionDto body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Me() is { } me ? new { Ok = _subscriptions.Remove(me, body.Endpoint ?? string.Empty) } : Forbid();
    }

    /// <summary>Whether this browser is registered for the signed-in user.</summary>
    /// <param name="body">Endpoint.</param>
    /// <returns>State.</returns>
    [HttpPost("Status")]
    public ActionResult<object> Status([FromBody] PushSubscriptionDto body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Me() is { } me ? new { Subscribed = _subscriptions.Has(me, body.Endpoint ?? string.Empty) } : Forbid();
    }

    private BadRequestObjectResult Error(string message) => BadRequest(new { errors = new List<string> { message } });

    private Guid? Me() => Guid.TryParse(User.FindFirstValue("Jellyfin-UserId"), out var id) ? id : null;
}

/// <summary>A browser's push subscription.</summary>
public sealed class PushSubscriptionDto
{
    /// <summary>Gets or sets the endpoint.</summary>
    public string? Endpoint { get; set; }

    /// <summary>Gets or sets the browser key (base64url).</summary>
    public string? P256dh { get; set; }

    /// <summary>Gets or sets the auth secret (base64url).</summary>
    public string? Auth { get; set; }
}
