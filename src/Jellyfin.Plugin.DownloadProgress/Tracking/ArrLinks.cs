using System;
using Jellyfin.Plugin.DownloadProgress.Clients;
using Jellyfin.Plugin.DownloadProgress.Configuration;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Addresses of Radarr, Sonarr and the download clients as admins' browsers reach them, for the card's links.
/// Only admins get links; they are built from the admin's own settings and fixed paths, never from input.
/// </summary>
/// <param name="Radarr">Radarr base address, or empty.</param>
/// <param name="Sonarr">Sonarr base address, or empty.</param>
/// <param name="Sabnzbd">SABnzbd base address, or empty.</param>
/// <param name="Qbittorrent">qBittorrent base address, or empty.</param>
public sealed record ArrLinks(string Radarr, string Sonarr, string Sabnzbd = "", string Qbittorrent = "")
{
    /// <summary>Gets links that build nothing.</summary>
    public static ArrLinks None { get; } = new(string.Empty, string.Empty);

    /// <summary>The link address if set, else the connection URL.</summary>
    /// <param name="c">The configuration.</param>
    /// <returns>The links.</returns>
    public static ArrLinks From(PluginConfiguration c)
    {
        ArgumentNullException.ThrowIfNull(c);
        static string Pick(string link, string url) => ServiceHttp.NormalizeBaseUrl(string.IsNullOrWhiteSpace(link) ? url : link) ?? string.Empty;
        return new ArrLinks(
            Pick(c.RadarrLinkUrl, c.RadarrUrl),
            Pick(c.SonarrLinkUrl, c.SonarrUrl),
            Pick(c.SabnzbdLinkUrl, c.SabnzbdUrl),
            Pick(c.QbittorrentLinkUrl, c.QbittorrentUrl));
    }

    /// <summary>The download client of the title's download: its name and web address.</summary>
    /// <param name="i">The item.</param>
    /// <returns>Name and address, or null without a download in a client the plugin knows or without an address.</returns>
    public (string Name, string Url)? Client(TrackedItem i)
    {
        ArgumentNullException.ThrowIfNull(i);
        foreach (var d in i.Downloads)
        {
            var link = d.Client switch
            {
                ClientKind.Sabnzbd when Sabnzbd.Length > 0 => ("SABnzbd", Sabnzbd + "/"),
                ClientKind.QBittorrent when Qbittorrent.Length > 0 => ("qBittorrent", Qbittorrent + "/"),
                _ => ((string, string)?)null,
            };
            if (link is not null)
            {
                return link;
            }
        }

        return null;
    }

    /// <summary>The title's page: Radarr /movie/{tmdb id}, Sonarr /series/{slug}.</summary>
    /// <param name="i">The item.</param>
    /// <returns>The address, or null when the app does not have the title or no address is set.</returns>
    public string? Page(TrackedItem i)
    {
        ArgumentNullException.ThrowIfNull(i);
        if (i.ArrId is null)
        {
            return null;
        }

        if (i.IsMovie)
        {
            // Radarr's movie pages are addressed by TMDB id (its "title slug" is that id).
            var id = i.TmdbId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? i.ArrSlug;
            return Radarr.Length == 0 || !IsSlug(id) ? null : $"{Radarr}/movie/{id}";
        }

        return Sonarr.Length == 0 || !IsSlug(i.ArrSlug) ? null : $"{Sonarr}/series/{i.ArrSlug}";
    }

    /// <summary>The app's download queue, while the title has a download.</summary>
    /// <param name="i">The item.</param>
    /// <returns>The address or null.</returns>
    public string? Queue(TrackedItem i)
    {
        ArgumentNullException.ThrowIfNull(i);
        var b = i.IsMovie ? Radarr : Sonarr;
        return b.Length == 0 || i.Downloads.Count == 0 ? null : $"{b}/activity/queue";
    }

    /// <summary>A slug goes into a path as is: lowercase letters, digits and dashes only.</summary>
    private static bool IsSlug(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 200)
        {
            return false;
        }

        foreach (var ch in s)
        {
            if (!(ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
            {
                return false;
            }
        }

        return true;
    }
}
