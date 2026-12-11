using System.Text.Json;
using System.Text.Json.Serialization;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>
/// Bodies for outbound webhooks. Only the spec's allow-list goes out: title, year, state, public TMDB poster URL and,
/// when the setting is on, the requester's name. Never keys, addresses, Jellyfin links, paths, releases or indexers.
/// </summary>
public static class WebhookPayloads
{
    private static readonly JsonSerializerOptions Options = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>Discord body: one embed, mentions switched off so a crafted title cannot ping anyone.</summary>
    /// <param name="a">Alert.</param>
    /// <param name="config">Settings.</param>
    /// <returns>JSON.</returns>
    public static string Discord(Alert a, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(config);
        var names = Names(a, config);
        var description = Cap(Capitalize(a.State), 300) + (names.Count > 0 ? "\nRequested by " + Cap(string.Join(", ", names), 200) : string.Empty);
        var body = new DiscordBody(
            "Download Progress",
            new DiscordMentions([]),
            [new DiscordEmbed(Cap(a.Name, 250), description, Color(a.Kind), a.PosterUrl is null ? null : new DiscordImage(a.PosterUrl))]);
        return JsonSerializer.Serialize(body, Options);
    }

    /// <summary>Generic body for ntfy-like or own receivers.</summary>
    /// <param name="a">Alert.</param>
    /// <param name="config">Settings.</param>
    /// <returns>JSON.</returns>
    public static string Generic(Alert a, PluginConfiguration config)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(config);
        var names = Names(a, config);
        var body = new GenericBody(
            a.Kind.ToString(),
            Cap(a.Title, 250),
            a.Year,
            a.SeasonNumber,
            a.Episodes.Count > 0 ? a.Episodes : null,
            a.State,
            a.PosterUrl,
            names.Count > 0 ? names : null);
        return JsonSerializer.Serialize(body, Options);
    }

    private static List<string> Names(Alert a, PluginConfiguration config) => config.WebhookIncludeRequesterName
        ? a.Requesters.Select(r => r.DisplayName).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => Cap(n!, 80)).Distinct(StringComparer.Ordinal).ToList()
        : [];

    private static string Cap(string s, int max)
    {
        var t = new string(s.Where(c => !char.IsControl(c)).ToArray());
        return t.Length > max ? t[..max] + "…" : t;
    }

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static int Color(AlertKind kind) => kind switch
    {
        AlertKind.Ready or AlertKind.EpisodesReady => 0x2E7D32,
        AlertKind.PendingApproval => 0x1565C0,
        _ => 0xB3261E,
    };

    private sealed record DiscordBody(
        [property: JsonPropertyName("username")] string Username,
        [property: JsonPropertyName("allowed_mentions")] DiscordMentions AllowedMentions,
        [property: JsonPropertyName("embeds")] IReadOnlyList<DiscordEmbed> Embeds);

    private sealed record DiscordMentions([property: JsonPropertyName("parse")] IReadOnlyList<string> Parse);

    private sealed record DiscordEmbed(
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("description")] string Description,
        [property: JsonPropertyName("color")] int Color,
        [property: JsonPropertyName("thumbnail")] DiscordImage? Thumbnail);

    private sealed record DiscordImage([property: JsonPropertyName("url")] string Url);

    private sealed record GenericBody(
        [property: JsonPropertyName("kind")] string Kind,
        [property: JsonPropertyName("title")] string Title,
        [property: JsonPropertyName("year")] int? Year,
        [property: JsonPropertyName("season")] int? Season,
        [property: JsonPropertyName("episodes")] IReadOnlyList<int>? Episodes,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("posterUrl")] string? PosterUrl,
        [property: JsonPropertyName("requestedBy")] IReadOnlyList<string>? RequestedBy);
}
