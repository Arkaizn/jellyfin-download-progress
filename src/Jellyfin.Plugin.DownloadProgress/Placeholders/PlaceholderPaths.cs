using System.Globalization;
using System.Text;

namespace Jellyfin.Plugin.DownloadProgress.Placeholders;

/// <summary>Where placeholders live: one folder per Jellyfin library under the placeholder root.</summary>
public static class PlaceholderPaths
{
    /// <summary>File that keeps an empty library placeholder folder visible to Jellyfin.</summary>
    public const string KeepFile = ".jdp-keep";

    /// <summary>Gets the placeholder folder of a library, for example /data/placeholders/anime-movies.</summary>
    /// <param name="root">The placeholder root.</param>
    /// <param name="libraryName">The Jellyfin library name.</param>
    /// <returns>The folder.</returns>
    public static string LibraryFolder(string root, string libraryName)
    {
        ArgumentNullException.ThrowIfNull(root);
        return Path.Combine(root, Slug(libraryName));
    }

    /// <summary>Makes a safe folder name: lower case letters, digits and dashes.</summary>
    /// <param name="value">Any text.</param>
    /// <returns>The slug, "library" when nothing is left.</returns>
    public static string Slug(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var sb = new StringBuilder();
        foreach (var ch in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (char.IsAsciiLetterOrDigit(ch))
            {
                sb.Append(char.ToLowerInvariant(ch));
            }
            else if (sb.Length > 0 && sb[^1] != '-')
            {
                sb.Append('-');
            }
        }

        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "library" : slug;
    }
}
