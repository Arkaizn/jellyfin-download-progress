using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>
/// The marker file that proves a folder is one of this plugin's placeholders: the item key plus an HMAC over the
/// key and the folder's path relative to the placeholder root, keyed by a per-install secret. A copied or
/// hand-made marker, or a marker in a moved folder, does not verify, so cleanup never touches such folders.
/// </summary>
public sealed class PlaceholderMarker
{
    /// <summary>The marker file name.</summary>
    public const string FileName = ".jdp-placeholder";

    private readonly SecretStore _secrets;

    /// <summary>
    /// Initializes a new instance of the <see cref="PlaceholderMarker"/> class.
    /// </summary>
    /// <param name="secrets">Secrets (holds the marker key).</param>
    public PlaceholderMarker(SecretStore secrets) => _secrets = secrets;

    /// <summary>Writes the marker into a folder.</summary>
    /// <param name="root">Placeholder root.</param>
    /// <param name="folder">Placeholder folder.</param>
    /// <param name="key">Item key.</param>
    public void Write(string root, string folder, string key)
    {
        var body = JsonSerializer.Serialize(new MarkerFile { V = 1, Key = key, Mac = Mac(key, Relative(root, folder)) });
        File.WriteAllText(Path.Combine(folder, FileName), body);
    }

    /// <summary>Reads and verifies a folder's marker.</summary>
    /// <param name="root">Placeholder root.</param>
    /// <param name="folder">Folder.</param>
    /// <returns>The item key when the marker verifies, else null.</returns>
    public string? Verify(string root, string folder)
    {
        var file = Path.Combine(folder, FileName);
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > 4096 || info.LinkTarget is not null)
            {
                return null;
            }

            var m = JsonSerializer.Deserialize<MarkerFile>(File.ReadAllText(file));
            if (m is null || m.V != 1 || string.IsNullOrEmpty(m.Key) || string.IsNullOrEmpty(m.Mac))
            {
                return null;
            }

            var expected = Mac(m.Key, Relative(root, folder));
            return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(m.Mac)) ? m.Key : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static string Relative(string root, string folder) =>
        Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(folder)).Replace('\\', '/');

    private string Mac(string key, string relative)
    {
        var secret = Encoding.UTF8.GetBytes(_secrets.GetOrCreate(SecretName.MarkerKey));
        var hash = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(key + "\n" + relative));
        return Convert.ToHexString(hash);
    }

    private sealed class MarkerFile
    {
        public int V { get; set; }

        public string Key { get; set; } = string.Empty;

        public string Mac { get; set; } = string.Empty;
    }
}
