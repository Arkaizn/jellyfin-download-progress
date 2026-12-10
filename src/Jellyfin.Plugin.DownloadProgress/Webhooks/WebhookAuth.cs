using System.Net.Http.Headers;
using System.Text;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Webhooks;

/// <summary>
/// Checks the shared secret on an inbound webhook. Accepted forms: <c>Authorization: Bearer &lt;secret&gt;</c>
/// (Seerr's "Authorization header" field) or HTTP Basic with the secret as password and any user name
/// (Radarr/Sonarr webhook connection). Never a query parameter: those end up in access logs.
/// </summary>
public static class WebhookAuth
{
    /// <summary>Returns whether the Authorization header carries the inbound secret.</summary>
    /// <param name="authorization">The raw Authorization header, if any.</param>
    /// <param name="secrets">The secret store.</param>
    /// <returns>True when the secret matches.</returns>
    public static bool IsAuthorized(string? authorization, SecretStore secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        var candidate = ExtractSecret(authorization);
        return candidate is not null && secrets.Matches(SecretName.InboundWebhookSecret, candidate);
    }

    /// <summary>Gets the secret part of a Bearer or Basic header.</summary>
    /// <param name="authorization">The raw header.</param>
    /// <returns>The candidate secret, or null.</returns>
    internal static string? ExtractSecret(string? authorization)
    {
        if (string.IsNullOrWhiteSpace(authorization) || authorization.Length > 1024
            || !AuthenticationHeaderValue.TryParse(authorization, out var header) || string.IsNullOrEmpty(header.Parameter))
        {
            return null;
        }

        if (header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
        {
            return header.Parameter;
        }

        if (header.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header.Parameter));
                var colon = decoded.IndexOf(':', StringComparison.Ordinal);
                return colon >= 0 && colon < decoded.Length - 1 ? decoded[(colon + 1)..] : null;
            }
            catch (FormatException)
            {
                return null;
            }
        }

        return null;
    }
}
