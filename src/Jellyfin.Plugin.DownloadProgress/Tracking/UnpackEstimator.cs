using System.Text.Json;
using Jellyfin.Plugin.DownloadProgress.Clients.Models;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.DownloadProgress.Tracking;

/// <summary>
/// Estimates how long unpacking takes on this server (spec: "about N min (estimate)" only with enough history).
/// Learns from SABnzbd's own history: finished jobs that were unpacked, their size and post-processing time. A server's disks and CPU set the pace, so a median of seconds per GB is honest enough;
/// with fewer than <see cref="MinSamples"/> jobs it gives no number at all.
/// </summary>
public sealed class UnpackEstimator
{
    /// <summary>Jobs needed before a number is shown.</summary>
    public const int MinSamples = 3;

    private const int MaxSamples = 20;
    private const double Gb = 1024d * 1024 * 1024;
    private static readonly TimeSpan Floor = TimeSpan.FromSeconds(30);

    private readonly string? _path;
    private readonly ILogger<UnpackEstimator> _logger;
    private readonly object _lock = new();
    private List<UnpackSample> _samples = [];

    /// <summary>Initializes a new instance of the <see cref="UnpackEstimator"/> class.</summary>
    /// <param name="paths">Application paths (the samples live next to the state file).</param>
    /// <param name="logger">Logger.</param>
    public UnpackEstimator(IApplicationPaths paths, ILogger<UnpackEstimator> logger)
        : this(Path.Combine(paths.PluginConfigurationsPath, "DownloadProgress", "unpack-samples.json"), logger)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="UnpackEstimator"/> class (tests: null path, no file).</summary>
    /// <param name="path">File for the samples, or null.</param>
    /// <param name="logger">Logger.</param>
    public UnpackEstimator(string? path, ILogger<UnpackEstimator> logger)
    {
        _path = path;
        _logger = logger;
        Load();
    }

    /// <summary>Gets the number of samples.</summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _samples.Count;
            }
        }
    }

    /// <summary>Takes in finished jobs from SABnzbd's history.</summary>
    /// <param name="slots">History slots.</param>
    public void Learn(IEnumerable<SabHistorySlot> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var fresh = slots.Where(Usable).Select(s => new UnpackSample(s.NzoId, s.Bytes, s.PostprocTime, s.Completed)).ToList();
        lock (_lock)
        {
            var known = _samples.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
            var kept = _samples.Concat(fresh.Where(x => !known.Contains(x.Id)))
                .OrderByDescending(x => x.Completed).ThenBy(x => x.Id, StringComparer.Ordinal).Take(MaxSamples).ToList();
            if (kept.Select(x => x.Id).SequenceEqual(_samples.Select(x => x.Id), StringComparer.Ordinal))
            {
                return; // nothing new worth keeping (older jobs than the kept ones): no write
            }

            _samples = kept;
            Save();
        }
    }

    /// <summary>Time left for an unpack, or null without enough history.</summary>
    /// <param name="bytes">Size of the job.</param>
    /// <param name="elapsed">Time already spent unpacking.</param>
    /// <returns>Estimate, at least 30 s while it runs, or null.</returns>
    public TimeSpan? Remaining(long bytes, TimeSpan elapsed)
    {
        double rate;
        lock (_lock)
        {
            if (_samples.Count < MinSamples || bytes <= 0)
            {
                return null;
            }

            var rates = _samples.Select(x => x.Seconds / (x.Bytes / Gb)).Order().ToList();
            rate = rates[rates.Count / 2];
        }

        var left = TimeSpan.FromSeconds(rate * (bytes / Gb)) - elapsed;
        return left > Floor ? left : Floor;
    }

    // Finished jobs that were unpacked. SABnzbd lists a Repair stage even when the quick check passed, and only
    // its wording tells a real repair apart (wording can change, see research 002): a repaired job is learned
    // too, and the median keeps such outliers from moving the estimate.
    private static bool Usable(SabHistorySlot s) =>
        s.Status == "Completed" && s.Bytes > 0 && s.PostprocTime >= 0 && !string.IsNullOrEmpty(s.NzoId)
        && s.StageLog.Any(x => x.Name == "Unpack");

    private void Load()
    {
        if (_path is null || !File.Exists(_path))
        {
            return;
        }

        try
        {
            _samples = JsonSerializer.Deserialize<List<UnpackSample>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Unpack history could not be read and starts empty ({Error})", ex.GetType().Name);
            _samples = [];
        }
    }

    private void Save()
    {
        if (_path is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_samples));
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Unpack history could not be saved ({Error})", ex.GetType().Name);
        }
    }

    /// <summary>One finished job.</summary>
    /// <param name="Id">nzo_id.</param>
    /// <param name="Bytes">Size.</param>
    /// <param name="Seconds">Post-processing time.</param>
    /// <param name="Completed">Unix time finished.</param>
    public sealed record UnpackSample(string Id, long Bytes, long Seconds, long Completed);
}
