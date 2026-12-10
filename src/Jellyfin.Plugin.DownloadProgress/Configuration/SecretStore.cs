using System.Security.Cryptography;
using System.Text.Json;
using MediaBrowser.Common.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>
/// Write-only secret storage in its own file next to the plugin configuration (not in the plugin's
/// XML configuration, which Jellyfin returns to admins). Values are never returned by any endpoint;
/// the settings API only reports whether each one is set.
/// </summary>
public sealed class SecretStore
{
    /// <summary>Secrets an admin may set through the settings page.</summary>
    public static readonly IReadOnlySet<SecretName> AdminSettable = new HashSet<SecretName>
    {
        SecretName.SeerrApiKey,
        SecretName.RadarrApiKey,
        SecretName.SonarrApiKey,
        SecretName.SabnzbdApiKey,
        SecretName.QbittorrentPassword,
        SecretName.DiscordWebhookUrl,
        SecretName.GenericWebhookUrl,
    };

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly Lock _lock = new();
    private readonly string _path;
    private Dictionary<string, string>? _cache;

    /// <summary>
    /// Initializes a new instance of the <see cref="SecretStore"/> class.
    /// </summary>
    /// <param name="paths">Jellyfin application paths.</param>
    public SecretStore(IApplicationPaths paths)
        : this(Path.Combine(paths.PluginConfigurationsPath, "DownloadProgress", "secrets.json"))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SecretStore"/> class with an explicit file (tests).
    /// </summary>
    /// <param name="path">The secrets file.</param>
    public SecretStore(string path)
    {
        _path = path;
    }

    /// <summary>Gets the value of a secret, or null. Server-side use only.</summary>
    /// <param name="name">The secret.</param>
    /// <returns>The value or null.</returns>
    public string? Get(SecretName name)
    {
        lock (_lock)
        {
            return Load().TryGetValue(name.ToString(), out var v) && v.Length > 0 ? v : null;
        }
    }

    /// <summary>Gets whether a secret has a value.</summary>
    /// <param name="name">The secret.</param>
    /// <returns>True when set.</returns>
    public bool IsSet(SecretName name) => Get(name) is not null;

    /// <summary>Sets a secret.</summary>
    /// <param name="name">The secret.</param>
    /// <param name="value">The value; empty clears it.</param>
    public void Set(SecretName name, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        lock (_lock)
        {
            var data = Load();
            if (value.Length == 0)
            {
                data.Remove(name.ToString());
            }
            else
            {
                data[name.ToString()] = value;
            }

            Save(data);
        }
    }

    /// <summary>Returns the secret, generating a random one first if it is missing.</summary>
    /// <param name="name">The secret.</param>
    /// <returns>The value.</returns>
    public string GetOrCreate(SecretName name)
    {
        lock (_lock)
        {
            var data = Load();
            if (!data.TryGetValue(name.ToString(), out var v) || v.Length == 0)
            {
                v = NewRandomToken();
                data[name.ToString()] = v;
                Save(data);
            }

            return v;
        }
    }

    /// <summary>Replaces a generated secret with a new random value.</summary>
    /// <param name="name">The secret.</param>
    /// <returns>The new value.</returns>
    public string Regenerate(SecretName name)
    {
        var v = NewRandomToken();
        Set(name, v);
        return v;
    }

    /// <summary>Gets which secrets are set, without their values.</summary>
    /// <returns>Name to "is set".</returns>
    public IReadOnlyDictionary<SecretName, bool> Status()
    {
        return Enum.GetValues<SecretName>().ToDictionary(n => n, IsSet);
    }

    /// <summary>All stored values, for redacting them from text before it is logged.</summary>
    /// <returns>The non-empty values.</returns>
    internal IReadOnlyCollection<string> AllValues()
    {
        lock (_lock)
        {
            return Load().Values.Where(v => v.Length >= 4).ToArray();
        }
    }

    /// <summary>Compares a presented secret in constant time.</summary>
    /// <param name="name">The secret.</param>
    /// <param name="presented">The value a caller presented.</param>
    /// <returns>True when equal.</returns>
    public bool Matches(SecretName name, string? presented)
    {
        var expected = Get(name);
        if (expected is null || string.IsNullOrEmpty(presented))
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(expected),
            System.Text.Encoding.UTF8.GetBytes(presented));
    }

    private static string NewRandomToken()
    {
        return Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    private Dictionary<string, string> Load()
    {
        if (_cache is not null)
        {
            return _cache;
        }

        _cache = File.Exists(_path)
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? []
            : [];
        return _cache;
    }

    private void Save(Dictionary<string, string> data)
    {
        var dir = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOptions));
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        File.Move(tmp, _path, overwrite: true);
        _cache = data;
    }
}
