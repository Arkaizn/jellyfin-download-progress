using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>Persists <see cref="ItemMemory"/> as one JSON file, written atomically, readable by the server user only.</summary>
public sealed class TrackingStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };
    private readonly string _path;
    private readonly ILogger<TrackingStore> _logger;
    private string? _lastWritten;

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackingStore"/> class.
    /// </summary>
    /// <param name="paths">Application paths.</param>
    /// <param name="logger">Logger.</param>
    public TrackingStore(IApplicationPaths paths, ILogger<TrackingStore> logger)
        : this(Path.Combine(paths.PluginConfigurationsPath, "DownloadProgress", "state.json"), logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TrackingStore"/> class with an explicit file (tests).
    /// </summary>
    /// <param name="path">File.</param>
    /// <param name="logger">Logger.</param>
    public TrackingStore(string path, ILogger<TrackingStore> logger)
    {
        _path = path;
        _logger = logger;
    }

    /// <summary>Loads the memory; an unreadable file starts empty (everything is rebuilt from the services).</summary>
    /// <returns>Memory by key.</returns>
    public Dictionary<string, ItemMemory> Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new Dictionary<string, ItemMemory>(StringComparer.Ordinal);
            }

            var json = File.ReadAllText(_path);
            var state = JsonSerializer.Deserialize<StateFile>(json, Options);
            _lastWritten = json;
            return new Dictionary<string, ItemMemory>(state?.Items ?? [], StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Tracking state unreadable; starting empty");
            return new Dictionary<string, ItemMemory>(StringComparer.Ordinal);
        }
    }

    /// <summary>Saves when anything changed.</summary>
    /// <param name="memory">Memory by key.</param>
    public void Save(IReadOnlyDictionary<string, ItemMemory> memory)
    {
        var json = JsonSerializer.Serialize(new StateFile { Version = 1, Items = memory.ToDictionary(kv => kv.Key, kv => kv.Value) }, Options);
        if (json == _lastWritten)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tmp, _path, overwrite: true);
            _lastWritten = json;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not save the tracking state");
        }
    }

    private sealed class StateFile
    {
        public int Version { get; set; }

        public Dictionary<string, ItemMemory> Items { get; set; } = [];
    }
}
