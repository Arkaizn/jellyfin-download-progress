using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>Checks a secret value before it is stored.</summary>
public static partial class SecretRules
{
    /// <summary>Validates a secret value.</summary>
    /// <param name="name">The secret.</param>
    /// <param name="value">The trimmed value (empty clears).</param>
    /// <param name="config">Current configuration (for the confirmed generic host).</param>
    /// <returns>An error, or null when valid.</returns>
    public static string? Validate(SecretName name, string value, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(config);
        if (value.Length == 0)
        {
            return null;
        }

        if (value.Length > 2048)
        {
            return "Value is too long.";
        }

        return name switch
        {
            SecretName.DiscordWebhookUrl => DiscordWebhook().IsMatch(value)
                ? null
                : "Discord webhook URLs look like https://discord.com/api/webhooks/<id>/<token>.",
            SecretName.GenericWebhookUrl => ValidateGeneric(value, config),
            _ => value.Any(char.IsControl) ? "Value contains control characters." : null,
        };
    }

    private static string? ValidateGeneric(string value, PluginConfiguration config)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return "Webhook URLs must start with https:// and carry no user name.";
        }

        if (!string.Equals(uri.IdnHost, config.GenericWebhookConfirmedHost, StringComparison.OrdinalIgnoreCase))
        {
            return "Confirm the host " + uri.IdnHost + " first: messages will be sent there.";
        }

        return null;
    }

    [GeneratedRegex(@"^https://(?:ptb\.|canary\.)?discord(?:app)?\.com/api/webhooks/\d{5,25}/[A-Za-z0-9_\-]{20,200}$")]
    private static partial Regex DiscordWebhook();
}
