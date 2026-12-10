namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>Gives services the current configuration (swappable in tests).</summary>
public interface IConfigProvider
{
    /// <summary>Gets the current configuration.</summary>
    PluginConfiguration Current { get; }

    /// <summary>Saves a new configuration.</summary>
    /// <param name="configuration">The configuration.</param>
    void Save(PluginConfiguration configuration);
}

/// <summary>Reads the configuration of the running plugin instance.</summary>
public sealed class PluginConfigProvider : IConfigProvider
{
    /// <inheritdoc />
    public PluginConfiguration Current => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <inheritdoc />
    public void Save(PluginConfiguration configuration)
    {
        var plugin = Plugin.Instance ?? throw new InvalidOperationException("plugin not loaded");
        plugin.UpdateConfiguration(configuration);
    }
}
