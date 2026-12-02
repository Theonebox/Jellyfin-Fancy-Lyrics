using System.Collections.Concurrent;
using System.Text.Json;
using MediaBrowser.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.Services;

/// <summary>
/// Saved lyric timing offsets, per song. Kept in one small JSON file in the plugin's
/// configuration folder, so it survives plugin updates and never touches the lyric files.
/// </summary>
/// <remarks>
/// An offset belongs to the song's lyrics, not to a user: once someone fixes the timing,
/// everyone sees the lyrics in time.
/// </remarks>
public sealed class OffsetStore
{
    public const int MaxOffsetMs = 10000;

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    private readonly string _path;
    private readonly ILogger<OffsetStore> _logger;
    private readonly object _writeLock = new();
    private readonly ConcurrentDictionary<Guid, int> _offsets;

    public OffsetStore(IApplicationPaths applicationPaths, ILogger<OffsetStore> logger)
    {
        _logger = logger;
        _path = Path.Combine(applicationPaths.PluginConfigurationsPath, "FancyLyrics", "offsets.json");
        _offsets = new ConcurrentDictionary<Guid, int>(Load());
    }

    public int Get(Guid itemId) => _offsets.TryGetValue(itemId, out var offset) ? offset : 0;

    public int Count => _offsets.Count;

    /// <summary>Saves an offset (0 removes it). Returns the value stored, clamped to ±10 s.</summary>
    public int Set(Guid itemId, int offsetMs)
    {
        var value = Math.Clamp(offsetMs, -MaxOffsetMs, MaxOffsetMs);
        if (value == 0)
        {
            _offsets.TryRemove(itemId, out _);
        }
        else
        {
            _offsets[itemId] = value;
        }

        Save();
        return value;
    }

    private Dictionary<Guid, int> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<Dictionary<Guid, int>>(File.ReadAllText(_path)) ?? new();
            }
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Fancy Lyrics: could not read saved lyric offsets: {Message}", exception.Message);
        }

        return new();
    }

    private void Save()
    {
        lock (_writeLock)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                // Write to a temporary file first, so a crash can't leave a half-written file.
                var temp = _path + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(_offsets.OrderBy(p => p.Key).ToDictionary(p => p.Key, p => p.Value), JsonOptions));
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Fancy Lyrics: could not save lyric offsets: {Message}", exception.Message);
            }
        }
    }
}
