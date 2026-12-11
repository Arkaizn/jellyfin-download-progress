using System.Reflection;
using System.Runtime.Loader;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Web;

/// <summary>
/// At startup, asks File Transformation to add the plugin's script to Jellyfin Web. Works without it: then the
/// web parts are simply missing and the settings page says so. Other plugins are found by name and called
/// through reflection, as their authors document (they live in other load contexts).
/// </summary>
public sealed class WebRegistrationTask : IScheduledTask
{
    /// <summary>Fixed id of the index.html transformation.</summary>
    public static readonly Guid TransformationId = Guid.Parse("4d0a3c1e-7a51-4c0b-9a2d-7f1e5b6a9c31");

    private readonly IServerConfigurationManager _serverConfig;
    private readonly ILogger<WebRegistrationTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebRegistrationTask"/> class.
    /// </summary>
    /// <param name="serverConfig">Server configuration.</param>
    /// <param name="logger">Logger.</param>
    public WebRegistrationTask(IServerConfigurationManager serverConfig, ILogger<WebRegistrationTask> logger)
    {
        _serverConfig = serverConfig;
        _logger = logger;
    }

    /// <summary>Gets a value indicating whether File Transformation took the registration.</summary>
    public static bool Registered { get; private set; }

    /// <summary>Gets a value indicating whether Plugin Pages is installed (it hosts the Downloads page).</summary>
    public static bool PluginPagesPresent => FindAssembly("Jellyfin.Plugin.PluginPages") is not null;

    /// <inheritdoc />
    public string Name => "Download Progress web client";

    /// <inheritdoc />
    public string Key => "DownloadProgressWebRegistration";

    /// <inheritdoc />
    public string Description => "Adds the Downloads page, poster bars and the home row to Jellyfin Web (needs File Transformation and Plugin Pages).";

    /// <inheritdoc />
    public string Category => "Download Progress";

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        IndexHtmlPatch.Root = IndexHtmlPatch.NormalizeRoot(_serverConfig.GetNetworkConfiguration().BaseUrl);
        var register = FindAssembly("Jellyfin.Plugin.FileTransformation")
            ?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface")
            ?.GetMethod("RegisterTransformation");
        if (register is null)
        {
            _logger.LogWarning("File Transformation is not installed: the Downloads page, poster bars and home row are not shown");
            return Task.CompletedTask;
        }

        var json = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["id"] = TransformationId.ToString(),
            ["fileNamePattern"] = "index.html",
            ["callbackAssembly"] = typeof(IndexHtmlPatch).Assembly.FullName!,
            ["callbackClass"] = typeof(IndexHtmlPatch).FullName!,
            ["callbackMethod"] = nameof(IndexHtmlPatch.Apply),
        });

        // The method takes a Newtonsoft JObject; build it from that parameter type, without referencing Newtonsoft.
        var payloadType = register.GetParameters()[0].ParameterType;
        var payload = payloadType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static, [typeof(string)])?.Invoke(null, [json]);
        register.Invoke(null, [payload]);
        Registered = true;
        _logger.LogInformation("Web client registered with File Transformation (Plugin Pages {State})", PluginPagesPresent ? "present" : "missing");
        progress?.Report(100);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers() => [new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger }];

    private static Assembly? FindAssembly(string name) =>
        AssemblyLoadContext.All.SelectMany(c => c.Assemblies)
            .FirstOrDefault(a => string.Equals(a.GetName().Name, name, StringComparison.Ordinal));
}
