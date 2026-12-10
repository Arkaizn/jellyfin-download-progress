using System.Net.Mime;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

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

    private BadRequestObjectResult Error(string message) => BadRequest(new { errors = new List<string> { message } });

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
