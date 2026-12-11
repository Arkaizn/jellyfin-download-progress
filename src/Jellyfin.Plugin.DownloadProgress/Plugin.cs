using System.Globalization;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;

namespace Jellyfin.Plugin.DownloadProgress;

/// <summary>
/// Download Progress: follows every request and download inside Jellyfin.
/// </summary>
public class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    /// <summary>The plugin id; also in build.yaml.</summary>
    public static readonly Guid PluginId = Guid.Parse("dc5f335b-3705-44fb-af5a-0537c88d8b7e");

    /// <summary>
    /// Initializes a new instance of the <see cref="Plugin"/> class.
    /// </summary>
    /// <param name="applicationPaths">Jellyfin application paths.</param>
    /// <param name="xmlSerializer">Jellyfin XML serializer.</param>
    public Plugin(IApplicationPaths applicationPaths, IXmlSerializer xmlSerializer)
        : base(applicationPaths, xmlSerializer)
    {
        Instance = this;
    }

    /// <summary>Gets the running instance.</summary>
    public static Plugin? Instance { get; private set; }

    /// <inheritdoc />
    public override string Name => "Download Progress";

    /// <inheritdoc />
    public override Guid Id => PluginId;

    /// <inheritdoc />
    public override string Description => "Follow every request and download inside Jellyfin.";

    /// <summary>Gets or sets the placeholder cleanup to run on uninstall; set while the placeholder manager runs.</summary>
    internal static Func<CancellationToken, Task>? UninstallCleanup { get; set; }

    /// <summary>
    /// Removes every placeholder and the placeholder folders from the libraries before Jellyfin deletes the
    /// plugin (README: Uninstall). Jellyfin calls this synchronously, so it waits at most two minutes; "Remove all
    /// placeholders" in the settings does the same by hand, for example before disabling the plugin.
    /// </summary>
    public override void OnUninstalling()
    {
        var cleanup = UninstallCleanup;
        if (cleanup is not null)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try
            {
                Task.Run(() => cleanup(timeout.Token), CancellationToken.None).Wait(TimeSpan.FromMinutes(2));
            }
            catch (AggregateException)
            {
                // the manager logged it; uninstalling goes on, and the README says how to clean up by hand
            }
        }

        base.OnUninstalling();
    }

    /// <inheritdoc />
    public IEnumerable<PluginPageInfo> GetPages()
    {
        return
        [
            new PluginPageInfo
            {
                Name = Name,
                EmbeddedResourcePath = string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}.Configuration.configPage.html",
                    GetType().Namespace),

                // also listed in the admin dashboard's menu, so the settings are one click away
                EnableInMainMenu = true,
                MenuIcon = "download",
            },
        ];
    }
}
