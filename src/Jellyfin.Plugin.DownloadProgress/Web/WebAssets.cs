using System.Reflection;
using System.Security.Cryptography;

namespace Jellyfin.Plugin.DownloadProgress.Web;

/// <summary>The built web client (embedded from web/dist), with a content hash for cache busting.</summary>
public static class WebAssets
{
    private static readonly Lazy<IReadOnlyDictionary<string, byte[]>> Files = new(Load);

    /// <summary>Gets a short hash over every asset, so a new build is never served from a browser cache.</summary>
    public static string Version { get; } = ComputeVersion();

    /// <summary>Returns an asset by its file name (client.js, client.css), or null.</summary>
    /// <param name="name">File name.</param>
    /// <returns>Bytes or null.</returns>
    public static byte[]? Get(string name) => Files.Value.TryGetValue(name, out var b) ? b : null;

    private static Dictionary<string, byte[]> Load()
    {
        var asm = typeof(WebAssets).Assembly;
        const string Prefix = "Jellyfin.Plugin.DownloadProgress.Web.dist.";
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith(Prefix, StringComparison.Ordinal)))
        {
            using var s = asm.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            result[name[Prefix.Length..]] = ms.ToArray();
        }

        return result;
    }

    private static string ComputeVersion()
    {
        using var sha = SHA256.Create();
        foreach (var (_, bytes) in Load().OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }

        sha.TransformFinalBlock([], 0, 0);
        return Convert.ToHexString(sha.Hash!)[..12].ToLowerInvariant();
    }
}
