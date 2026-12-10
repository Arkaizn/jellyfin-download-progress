using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Clients.Models;

/// <summary>JSON options for the services' responses: case-insensitive, numbers may come as strings (SABnzbd).</summary>
public static class Json
{
    /// <summary>Gets the shared options.</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    /// <summary>Deserializes, throwing <see cref="JsonException"/> on null.</summary>
    /// <typeparam name="T">Target type.</typeparam>
    /// <param name="json">JSON text.</param>
    /// <returns>The value.</returns>
    public static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("empty response");
}
