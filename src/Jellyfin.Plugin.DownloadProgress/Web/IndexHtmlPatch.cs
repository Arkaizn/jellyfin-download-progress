using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Web;

/// <summary>What File Transformation hands to a callback.</summary>
public sealed class PatchRequestPayload
{
    /// <summary>Gets or sets the current file contents.</summary>
    [JsonPropertyName("contents")]
    public string? Contents { get; set; }
}

/// <summary>Adds the plugin's script and stylesheet to Jellyfin Web's index.html (called by File Transformation).</summary>
public static class IndexHtmlPatch
{
    /// <summary>Marker that keeps the patch from being applied twice.</summary>
    public const string Marker = "data-jdp-client";

    /// <summary>Patches index.html.</summary>
    /// <param name="payload">The file.</param>
    /// <returns>The patched file.</returns>
    public static string Apply(PatchRequestPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var html = payload.Contents ?? string.Empty;
        if (html.Contains(Marker, StringComparison.Ordinal))
        {
            return html;
        }

        var root = BaseUrl();
        var v = WebAssets.Version;
        var link = $"<link rel=\"stylesheet\" {Marker} href=\"{root}/DownloadProgress/Web/client.css?v={v}\" />";
        var script = $"<script {Marker} src=\"{root}/DownloadProgress/Web/client.js?v={v}\" defer></script>";
        return html.Replace("</head>", link + "</head>", StringComparison.Ordinal)
            .Replace("</body>", script + "</body>", StringComparison.Ordinal);
    }

    /// <summary>Gets or sets Jellyfin's base URL path ("" or "/jellyfin"), set at registration.</summary>
    public static string Root { get; set; } = string.Empty;

    /// <summary>Turns a configured base URL into a safe path prefix.</summary>
    /// <param name="baseUrl">Configured value.</param>
    /// <returns>"" or "/segment".</returns>
    public static string NormalizeRoot(string? baseUrl)
    {
        var b = baseUrl?.Trim().Trim('/') ?? string.Empty;
        // Only a plain path is ever written into the page.
        return b.Length > 0 && b.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/') ? "/" + b : string.Empty;
    }

    private static string BaseUrl() => Root;
}
