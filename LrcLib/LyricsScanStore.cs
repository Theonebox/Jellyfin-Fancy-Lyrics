using System.Collections.Concurrent;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>How good a song's lyrics are. Higher is better.</summary>
public enum LyricsQuality
{
    /// <summary>LRCLIB says the song is instrumental.</summary>
    Instrumental = -1,

    None = 0,
    Plain = 1,
    LineTimed = 2,
    WordTimed = 3
}

/// <summary>
/// What the "download best lyrics" task learned about each song, so later runs don't ask
/// LRCLIB again for songs it couldn't improve (until the recheck period has passed), plus a
/// summary of the last run for the settings page.
/// </summary>
public sealed class LyricsScanStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly string _path;
    private readonly string _summaryPath;
    private readonly ILogger<LyricsScanStore> _logger;
    private readonly ConcurrentDictionary<Guid, Entry> _entries;

    public LyricsScanStore(IApplicationPaths applicationPaths, ILogger<LyricsScanStore> logger)
    {
        _logger = logger;
        var folder = Path.Combine(applicationPaths.PluginConfigurationsPath, "FancyLyrics");
        _path = Path.Combine(folder, "lyrics-scan.json");
        _summaryPath = Path.Combine(folder, "lyrics-scan-summary.json");
        _entries = new ConcurrentDictionary<Guid, Entry>(Read<Dictionary<Guid, Entry>>(_path) ?? new());
        LastRun = Read<RunSummary>(_summaryPath);
    }

    /// <summary>One song: when LRCLIB was last asked, and the best quality it had then.</summary>
    public sealed record Entry(DateTime CheckedUtc, LyricsQuality Best);

    public sealed record RunSummary(
        DateTime StartedUtc,
        DateTime FinishedUtc,
        int Songs,
        int Checked,
        int Added,
        int Upgraded,
        int AlreadyBest,
        int NotFound,
        int Skipped,
        int KeptFiles,
        int Failed,
        bool Cancelled);

    public RunSummary? LastRun { get; private set; }

    public Entry? Get(Guid itemId) => _entries.TryGetValue(itemId, out var entry) ? entry : null;

    public void Set(Guid itemId, LyricsQuality best) => _entries[itemId] = new Entry(DateTime.UtcNow, best);

    public void Clear()
    {
        _entries.Clear();
        Save();
    }

    public void Save()
    {
        Write(_path, _entries.ToDictionary(p => p.Key, p => p.Value));
    }

    public void SaveSummary(RunSummary summary)
    {
        LastRun = summary;
        Write(_summaryPath, summary);
    }

    private T? Read<T>(string path)
        where T : class
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonOptions) : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Fancy Lyrics: could not read {Path}: {Message}", path, exception.Message);
            return null;
        }
    }

    private void Write<T>(string path, T value)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Fancy Lyrics: could not save {Path}: {Message}", path, exception.Message);
        }
    }
}
