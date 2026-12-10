using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Folder and file names of placeholders.</summary>
public static class PlaceholderLayout
{
    /// <summary>Video file name used for every placeholder clip.</summary>
    public const string ClipExtension = ".mp4";

    /// <summary>"Title (Year)", safe as a folder name on every platform.</summary>
    /// <param name="title">Title.</param>
    /// <param name="year">Year.</param>
    /// <returns>Name.</returns>
    public static string TitleFolder(string title, int? year)
    {
        var name = SafeName(title);
        return year is int y ? string.Create(CultureInfo.InvariantCulture, $"{name} ({y})") : name;
    }

    /// <summary>"Season 01".</summary>
    /// <param name="season">Season.</param>
    /// <returns>Name.</returns>
    public static string SeasonFolder(int season) => string.Create(CultureInfo.InvariantCulture, $"Season {season:00}");

    /// <summary>Episode file base name, for example "Pioneer One S01E01".</summary>
    /// <param name="seriesFolder">Series folder name.</param>
    /// <param name="season">Season.</param>
    /// <returns>Name without extension.</returns>
    public static string EpisodeBase(string seriesFolder, int season) => string.Create(CultureInfo.InvariantCulture, $"{seriesFolder} S{season:00}E01");

    /// <summary>Removes characters that are not allowed in file names, and leading/trailing dots and spaces.</summary>
    /// <param name="value">Any text (untrusted).</param>
    /// <returns>A safe name, "Untitled" when nothing is left.</returns>
    public static string SafeName(string? value)
    {
        var sb = new StringBuilder();
        foreach (var ch in value ?? string.Empty)
        {
            if (char.IsControl(ch) || ch is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*')
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(ch);
            }
        }

        var name = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim('.', ' ');
        if (name.Length > 100)
        {
            name = name[..100].TrimEnd('.', ' ');
        }

        return name.Length == 0 || name is "." or ".." ? "Untitled" : name;
    }
}
