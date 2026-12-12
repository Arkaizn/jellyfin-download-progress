using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Writes a <see cref="Step"/> by name. Reads names, and the numbers state files from 0.3 and older hold: those
/// count in the old order, before <see cref="Step.Approved"/> existed.
/// </summary>
public sealed class StepJsonConverter : JsonConverter<Step>
{
    private static readonly Step[] Legacy =
    [
        Step.PendingApproval, Step.Searching, Step.WaitingForRelease, Step.Grabbed, Step.Downloading, Step.Paused,
        Step.Verifying, Step.Repairing, Step.Unpacking, Step.Importing, Step.WaitingForJellyfin, Step.Ready,
    ];

    /// <inheritdoc />
    public override Step Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out var n))
        {
            return n >= 0 && n < Legacy.Length ? Legacy[n] : Step.Searching;
        }

        return reader.TokenType == JsonTokenType.String && Enum.TryParse<Step>(reader.GetString(), false, out var s) ? s : Step.Searching;
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, Step value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }

    /// <inheritdoc />
    public override Step ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var name = reader.GetString();
        if (int.TryParse(name, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var n))
        {
            return n >= 0 && n < Legacy.Length ? Legacy[n] : Step.Searching;
        }

        return Enum.TryParse<Step>(name, false, out var s) ? s : Step.Searching;
    }

    /// <inheritdoc />
    public override void WriteAsPropertyName(Utf8JsonWriter writer, Step value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WritePropertyName(value.ToString());
    }
}
