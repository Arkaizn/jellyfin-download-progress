namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// The one place where the plugin takes a URL from a browser: a push subscription. It must point at a known push
/// service (HTTPS, port 443, an exact host or a subdomain of one), so the server never calls an address a user chose.
/// </summary>
public static class PushEndpoints
{
    private static readonly string[] Exact = ["fcm.googleapis.com", "android.googleapis.com", "updates.push.services.mozilla.com"];
    private static readonly string[] Suffixes = [".push.apple.com", ".notify.windows.com"];

    /// <summary>Checks a subscription endpoint.</summary>
    /// <param name="endpoint">Endpoint URL.</param>
    /// <param name="uri">Parsed URL.</param>
    /// <returns>True when it is a known push service.</returns>
    public static bool IsAllowed(string? endpoint, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrEmpty(endpoint) || endpoint.Length > 1024
            || !Uri.TryCreate(endpoint, UriKind.Absolute, out var u)
            || u.Scheme != Uri.UriSchemeHttps || u.Port != 443 || !string.IsNullOrEmpty(u.UserInfo) || u.HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        var host = u.IdnHost.ToLowerInvariant();
        if (Exact.Contains(host, StringComparer.Ordinal) || Suffixes.Any(s => host.EndsWith(s, StringComparison.Ordinal) && host.Length > s.Length))
        {
            uri = u;
            return true;
        }

        return false;
    }
}
