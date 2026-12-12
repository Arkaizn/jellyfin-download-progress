using System.Xml;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.DownloadProgress.Configuration;

/// <summary>One Jellyfin Enhanced feature that overlaps with this plugin, and where to turn it off.</summary>
/// <param name="Feature">What JE shows.</param>
/// <param name="Where">Path in JE's settings.</param>
/// <param name="Setting">The switch to turn off.</param>
public sealed record OverlapNotice(string Feature, string Where, string Setting);

/// <summary>
/// Spec: if Jellyfin Enhanced runs with its download features on, the settings say which JE switch to turn off.
/// Reads JE's own settings file (names from JE 12.19's PluginConfiguration and admin/sections.js); never changes it.
/// </summary>
public sealed class JellyfinEnhancedCheck
{
    private const string PluginName = "Jellyfin Enhanced";
    private const string ConfigFile = "Jellyfin.Plugin.JellyfinEnhanced.xml";

    private readonly IPluginManager _plugins;
    private readonly IApplicationPaths _paths;
    private (DateTime At, bool On) _calendar = (DateTime.MinValue, false);

    /// <summary>Initializes a new instance of the <see cref="JellyfinEnhancedCheck"/> class.</summary>
    /// <param name="plugins">Plugin manager.</param>
    /// <param name="paths">Paths.</param>
    public JellyfinEnhancedCheck(IPluginManager plugins, IApplicationPaths paths)
    {
        _plugins = plugins;
        _paths = paths;
    }

    /// <summary>The overlapping features that are on right now.</summary>
    /// <returns>Notices, empty when JE is absent or its download features are off.</returns>
    public IReadOnlyList<OverlapNotice> Current()
    {
        var (active, xml) = Load();
        return Evaluate(active, xml);
    }

    /// <summary>Whether Jellyfin Enhanced's Calendar page (<c>#/calendar</c>) is on; read at most once a minute.</summary>
    /// <returns>True when on.</returns>
    public bool CalendarPageOn()
    {
        var now = DateTime.UtcNow;
        if (now - _calendar.At > TimeSpan.FromMinutes(1))
        {
            var (active, xml) = Load();
            _calendar = (now, CalendarOn(active, xml));
        }

        return _calendar.On;
    }

    /// <summary>Whether JE's Calendar page is on (off by default in JE).</summary>
    /// <param name="installed">Whether JE is installed and active.</param>
    /// <param name="xml">Its settings file, or null.</param>
    /// <returns>True when on.</returns>
    public static bool CalendarOn(bool installed, string? xml) =>
        installed && Read(xml).TryGetValue("CalendarPageEnabled", out var v) && string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);

    private (bool Active, string? Xml) Load()
    {
        var active = _plugins.Plugins.Any(p => p.Name == PluginName && p.Manifest.Status == PluginStatus.Active);
        var file = Path.Combine(_paths.PluginConfigurationsPath, ConfigFile);
        string? xml = null;
        if (active && File.Exists(file))
        {
            try
            {
                xml = File.ReadAllText(file);
            }
            catch (IOException)
            {
                xml = null;
            }
        }

        return (active, xml);
    }

    /// <summary>Decides from JE's state and settings file.</summary>
    /// <param name="installed">Whether JE is installed and active.</param>
    /// <param name="xml">Its settings file, or null when it never saved settings (its defaults apply).</param>
    /// <returns>Notices.</returns>
    public static IReadOnlyList<OverlapNotice> Evaluate(bool installed, string? xml)
    {
        if (!installed)
        {
            return [];
        }

        var values = Read(xml);
        bool On(string name, bool fallback) => values.TryGetValue(name, out var v) ? string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : fallback;

        var notices = new List<OverlapNotice>();
        if (On("ArrSearchEnabled", false) && On("ArrStatusArtworkProgressEnabled", true))
        {
            notices.Add(new OverlapNotice(
                "a download ring on posters (for admins)",
                "Jellyfin Enhanced settings › *arr › Search & Manage",
                "Show download progress on artwork"));
        }

        if (On("DownloadsPageEnabled", false) && On("ShowDownloadsInRequests", true))
        {
            notices.Add(new OverlapNotice(
                "a Downloads list on its Requests page",
                "Jellyfin Enhanced settings › Pages › Requests Page",
                "Show Downloads in Requests Page"));
        }

        return notices;
    }

    private static Dictionary<string, string> Read(string? xml)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(xml))
        {
            return values;
        }

        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            foreach (var e in System.Xml.Linq.XDocument.Load(reader).Root?.Elements() ?? [])
            {
                values[e.Name.LocalName] = e.Value.Trim();
            }
        }
        catch (XmlException)
        {
            // unreadable: fall back to JE's defaults
        }

        return values;
    }
}
