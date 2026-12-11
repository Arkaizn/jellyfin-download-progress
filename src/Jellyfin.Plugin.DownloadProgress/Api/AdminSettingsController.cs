using System.Net.Mime;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Configuration;
using Jellyfin.Plugin.DownloadProgress.Placeholders;

namespace Jellyfin.Plugin.DownloadProgress.Api;

/// <summary>
/// Admin settings. Secrets are write-only: this controller never returns a key, password or webhook URL,
/// only whether each one is set. The one exception is the inbound webhook secret, which admins must copy
/// into Seerr/Radarr/Sonarr.
/// </summary>
[ApiController]
[Route("DownloadProgress/Admin")]
[Authorize(Policy = Policies.RequiresElevation)]
[Produces(MediaTypeNames.Application.Json)]
public class AdminSettingsController : ControllerBase
{
    private readonly IConfigProvider _config;
    private readonly SecretStore _secrets;
    private readonly ConnectionTester _tester;
    private readonly ServiceHttp _http;

    /// <summary>
    /// Initializes a new instance of the <see cref="AdminSettingsController"/> class.
    /// </summary>
    /// <param name="config">Configuration.</param>
    /// <param name="secrets">Secrets.</param>
    /// <param name="tester">Connection tester.</param>
    /// <param name="http">Service HTTP.</param>
    public AdminSettingsController(IConfigProvider config, SecretStore secrets, ConnectionTester tester, ServiceHttp http)
    {
        _config = config;
        _secrets = secrets;
        _tester = tester;
        _http = http;
    }

    /// <summary>Lists the Jellyfin libraries and whether each mapped library already has its placeholder folder.</summary>
    /// <param name="library">Library manager.</param>
    /// <returns>Libraries.</returns>
    [HttpGet("Libraries")]
    public ActionResult<object> GetLibraries([FromServices] ILibraryManager library)
    {
        ArgumentNullException.ThrowIfNull(library);
        var root = _config.Current.PlaceholderRoot;
        return new
        {
            Libraries = library.GetVirtualFolders().Select(v => new
            {
                v.Name,
                v.CollectionType,
                Locations = v.Locations,
                PlaceholderFolder = string.IsNullOrEmpty(root) ? null : PlaceholderPaths.LibraryFolder(root, v.Name),
                HasPlaceholderFolder = !string.IsNullOrEmpty(root)
                    && v.Locations.Any(l => Path.TrimEndingDirectorySeparator(l) == PlaceholderPaths.LibraryFolder(root, v.Name)),
            }).ToList(),
        };
    }

    /// <summary>Root folders and quality profiles of Radarr and Sonarr, for the library mapping (null when unreachable).</summary>
    /// <param name="api">Service API.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Per app: root folders and quality profiles.</returns>
    [HttpGet("ArrFolders")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "MVC actions are instance members.")]
    public async Task<ActionResult<object>> GetArrFolders([FromServices] IServiceApi api, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(api);
        async Task<object?> Read(ServiceKind kind)
        {
            if (!api.IsConfigured(kind))
            {
                return null;
            }

            try
            {
                var folders = await api.GetAsync<List<Clients.Models.ArrRootFolder>>(kind, "/api/v3/rootfolder", null, cancellationToken).ConfigureAwait(false);
                var profiles = await api.GetAsync<List<Clients.Models.ArrQualityProfile>>(kind, "/api/v3/qualityprofile", null, cancellationToken).ConfigureAwait(false);
                return new
                {
                    RootFolders = folders.Select(f => Path.TrimEndingDirectorySeparator(f.Path)).ToList(),
                    Profiles = profiles.Select(p => new { p.Id, p.Name }).ToList(),
                };
            }
            catch (ServiceException)
            {
                return null;
            }
        }

        return new { Radarr = await Read(ServiceKind.Radarr).ConfigureAwait(false), Sonarr = await Read(ServiceKind.Sonarr).ConfigureAwait(false) };
    }

    /// <summary>Adds the plugin's placeholder folder for one library to that library (the one-click step).</summary>
    /// <param name="name">Library name, as listed.</param>
    /// <param name="library">Library manager.</param>
    /// <param name="refresh">Targeted refresh.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Done or the reason.</returns>
    [HttpPost("Libraries/{name}/AddPlaceholderFolder")]
    public async Task<ActionResult<object>> AddPlaceholderFolder(
        [FromRoute] string name, [FromServices] ILibraryManager library, [FromServices] TargetedRefresh refresh, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(refresh);
        ArgumentNullException.ThrowIfNull(library);
        var root = _config.Current.PlaceholderRoot;
        if (string.IsNullOrEmpty(root))
        {
            return Error("Set the placeholder folder first.");
        }

        var folder = library.GetVirtualFolders().FirstOrDefault(v => v.Name == name);
        if (folder is null)
        {
            return Error("Unknown library.");
        }

        var path = PlaceholderPaths.LibraryFolder(root, folder.Name);
        if (!folder.Locations.Any(l => Path.TrimEndingDirectorySeparator(l) == path))
        {
            // Jellyfin skips empty folders when a path is added (docs/research/002), so the folder gets a keep file.
            Directory.CreateDirectory(path);
            System.IO.File.WriteAllText(Path.Combine(path, PlaceholderPaths.KeepFile), "Download Progress placeholders. Safe to delete together with this folder.\n");
            library.AddMediaPath(folder.Name, new MediaPathInfo(path));
        }

        await refresh.SyncLibraryPathsAsync(cancellationToken).ConfigureAwait(false); // the library takes in the new path now
        return new { Ok = true, Path = path };
    }

    /// <summary>
    /// Sends a sample "ready" alert to the calling admin's open sessions and to the configured webhooks, so the
    /// admin can check Discord and the in-app message. The sample carries no real request or requester.
    /// </summary>
    /// <param name="channels">Alert channels.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>Done.</returns>
    [HttpPost("Notifications/Test")]
    public async Task<ActionResult<object>> TestAlert([FromServices] IEnumerable<Notifications.IAlertChannel> channels, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirst("Jellyfin-UserId")?.Value, out var me))
        {
            return Forbid();
        }

        var sample = new Notifications.Alert(
            Notifications.AlertKind.Ready, "test", "Download Progress test", null, null, null, null,
            [new Tracking.Requester(me, "test")], Tracking.AttentionReason.None, []);
        foreach (var channel in channels)
        {
            await channel.SendAsync(sample, new HashSet<Guid> { me }, cancellationToken).ConfigureAwait(false);
        }

        return new { Ok = true };
    }

    private BadRequestObjectResult Error(string message) => BadRequest(new { errors = new List<string> { message } });

    /// <summary>Placeholder folders left in place because they hold files the plugin did not write.</summary>
    /// <param name="manager">Placeholder manager.</param>
    /// <returns>Folder and the unknown file names.</returns>
    [HttpGet("Placeholders/Problems")]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "MVC actions are instance members.")]
    public ActionResult<object> GetPlaceholderProblems([FromServices] PlaceholderManager manager)
    {
        ArgumentNullException.ThrowIfNull(manager);
        return manager.Problems.Where(p => Directory.Exists(p.Key)).OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new { Folder = p.Key, Files = p.Value.Select(Path.GetFileName).ToList() }).ToList();
    }

    /// <summary>Before uninstalling: takes the placeholder folders out of the libraries and deletes the placeholders.</summary>
    /// <param name="manager">Placeholder manager.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>What was done; folders left behind are named (they hold files the plugin did not write).</returns>
    [HttpPost("Placeholders/RemoveAll")]
    public async Task<ActionResult<object>> RemoveAllPlaceholders([FromServices] PlaceholderManager manager, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manager);
        var (paths, removed, left) = await manager.RemoveAllAsync(cancellationToken).ConfigureAwait(false);
        return new { Configured = _config.Current.PlaceholderRoot.Length > 0, LibraryPaths = paths, Removed = removed, Left = left };
    }

    /// <summary>Jellyfin Enhanced features that overlap with this plugin and are on, with the switch to turn off.</summary>
    /// <param name="check">Check.</param>
    /// <returns>Notices.</returns>
    [HttpGet("Overlaps")]
    public ActionResult<IReadOnlyList<OverlapNotice>> Overlaps([FromServices] JellyfinEnhancedCheck check)
    {
        ArgumentNullException.ThrowIfNull(check);
        return Ok(check.Current());
    }

    /// <summary>Gets how many requests the plugin sent to each service since it started.</summary>
    /// <returns>Counts by service name, and the start time.</returns>
    [HttpGet("Diagnostics")]
    public ActionResult<object> Diagnostics()
    {
        return new
        {
            Since = _http.CountingSince,
            Requests = _http.RequestCounts().ToDictionary(p => p.Key.ToString(), p => p.Value),
        };
    }

    /// <summary>Gets the settings, with secrets reduced to "set" flags.</summary>
    /// <returns>The settings.</returns>
    [HttpGet("Settings")]
    public ActionResult<SettingsDto> GetSettings()
    {
        return SettingsDto.From(_config.Current, _secrets);
    }

    /// <summary>Saves the non-secret settings.</summary>
    /// <param name="body">The settings.</param>
    /// <returns>The saved settings.</returns>
    [HttpPost("Settings")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult<SettingsDto> SaveSettings([FromBody] SettingsUpdateDto body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var errors = body.ApplyTo(_config.Current, out var updated);
        if (errors.Count > 0)
        {
            return BadRequest(new { errors });
        }

        _config.Save(updated);
        _http.ResetSessions();
        return SettingsDto.From(_config.Current, _secrets);
    }

    /// <summary>Sets one secret. The value is never sent back.</summary>
    /// <param name="name">The secret's name.</param>
    /// <param name="body">The value.</param>
    /// <returns>No content.</returns>
    [HttpPost("Secrets/{name}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult SetSecret([FromRoute] string name, [FromBody] SecretValueDto body)
    {
        ArgumentNullException.ThrowIfNull(body);
        if (!Enum.TryParse<SecretName>(name, ignoreCase: false, out var secret) || !SecretStore.AdminSettable.Contains(secret))
        {
            return Error("Unknown secret.");
        }

        var value = (body.Value ?? string.Empty).Trim();
        var error = SecretRules.Validate(secret, value, _config.Current);
        if (error is not null)
        {
            return Error(error);
        }

        _secrets.Set(secret, value);
        _http.ResetSessions();
        return NoContent();
    }

    /// <summary>Clears one secret.</summary>
    /// <param name="name">The secret's name.</param>
    /// <returns>No content.</returns>
    [HttpDelete("Secrets/{name}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public ActionResult ClearSecret([FromRoute] string name)
    {
        if (!Enum.TryParse<SecretName>(name, ignoreCase: false, out var secret) || !SecretStore.AdminSettable.Contains(secret))
        {
            return Error("Unknown secret.");
        }

        _secrets.Set(secret, string.Empty);
        return NoContent();
    }

    /// <summary>Replaces the inbound webhook secret; Seerr/Radarr/Sonarr must then be updated.</summary>
    /// <returns>The settings, with the new secret.</returns>
    [HttpPost("InboundSecret/Regenerate")]
    public ActionResult<SettingsDto> RegenerateInboundSecret()
    {
        _secrets.Regenerate(SecretName.InboundWebhookSecret);
        return SettingsDto.From(_config.Current, _secrets);
    }

    /// <summary>Tests one configured service. Takes no URL: it always uses the saved settings.</summary>
    /// <param name="service">Seerr, Radarr, Sonarr, Sabnzbd or QBittorrent.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The result.</returns>
    [HttpPost("Test/{service}")]
    public async Task<ActionResult<ConnectionTestResult>> TestConnection([FromRoute] string service, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<ServiceKind>(service, ignoreCase: true, out var kind))
        {
            return Error("Unknown service.");
        }

        return await _tester.TestAsync(kind, cancellationToken).ConfigureAwait(false);
    }
}
