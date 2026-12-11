namespace Jellyfin.Plugin.DownloadProgress.Notifications;

/// <summary>Short texts for in-app messages and push. Titles are untrusted: markup characters are swapped for look-alikes.</summary>
public static class MessageText
{
    /// <summary>Heading.</summary>
    /// <param name="a">Alert.</param>
    /// <returns>Text.</returns>
    public static string Header(Alert a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return a.Kind switch
        {
            AlertKind.Ready or AlertKind.EpisodesReady => "Ready to watch",
            AlertKind.PendingApproval => "Waiting for approval",
            _ => "Needs attention",
        };
    }

    /// <summary>Body.</summary>
    /// <param name="a">Alert.</param>
    /// <returns>Text.</returns>
    public static string Body(Alert a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var name = Plain(a.Name);
        return a.Kind switch
        {
            AlertKind.Ready => $"{name} is ready to watch.",
            AlertKind.EpisodesReady => $"{name}: {a.State}.",
            AlertKind.PendingApproval => $"{name} was requested and waits for approval.",
            _ => $"{name}: {Alert.ReasonText(a.Reason)}.",
        };
    }

    /// <summary>Makes untrusted text inert in any HTML a client might build from it, and caps its length.</summary>
    /// <param name="s">Text.</param>
    /// <returns>Plain text.</returns>
    public static string Plain(string s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var t = new string(s.Where(c => !char.IsControl(c)).ToArray())
            .Replace('<', '‹').Replace('>', '›').Replace('&', '＆').Replace('"', '”');
        return t.Length > 200 ? t[..200] + "…" : t;
    }
}
