using System.Collections.Concurrent;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Lyrics;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Lyrics;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>
/// Gets lyrics from LRCLIB for a song that has none, when the lyrics view asks for them.
/// Optionally saves them through Jellyfin (next to the media or in the metadata folder,
/// following the library's lyric settings), so the next play doesn't need LRCLIB.
/// </summary>
public sealed class LyricsFetchService
{
    private readonly LrcLibClient _client;
    private readonly ILyricManager _lyricManager;
    private readonly IEnumerable<ILyricParser> _parsers;
    private readonly ILogger<LyricsFetchService> _logger;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;

    // One fetch per song at a time, even if several clients ask at once.
    private readonly ConcurrentDictionary<Guid, Lazy<Task<FetchResult>>> _inFlight = new();

    public LyricsFetchService(
        LrcLibClient client,
        ILyricManager lyricManager,
        IEnumerable<ILyricParser> parsers,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        ILogger<LyricsFetchService> logger)
    {
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _client = client;
        _lyricManager = lyricManager;
        _parsers = parsers.OrderBy(parser => parser.Priority).ToList();
        _logger = logger;
    }

    public sealed record FetchResult(LyricDto? Lyrics, string Source, bool Saved, bool Instrumental)
    {
        public static FetchResult None { get; } = new(null, "none", false, false);
    }

    public Task<FetchResult> FetchAsync(Audio audio, bool save)
    {
        var lazy = _inFlight.GetOrAdd(audio.Id, _ => new Lazy<Task<FetchResult>>(() => FetchCoreAsync(audio, save)));
        var task = lazy.Value;
        task.ContinueWith(_ => _inFlight.TryRemove(audio.Id, out var _), TaskScheduler.Default);
        return task;
    }

    private async Task<FetchResult> FetchCoreAsync(Audio audio, bool save)
    {
        // The request that started this may be cancelled (the user skipped the song); finishing
        // anyway means the result is cached for the next time.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;

        var existing = await _lyricManager.GetLyricsAsync(audio, token).ConfigureAwait(false);
        if (existing is not null)
        {
            return new FetchResult(existing, "local", false, false);
        }

        var artist = audio.Artists?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
            ?? audio.AlbumArtists?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        double? duration = audio.RunTimeTicks is > 0 ? TimeSpan.FromTicks(audio.RunTimeTicks.Value).TotalSeconds : null;

        var records = await LrcLibMatcher.FindAsync(_client, audio.Name, artist, audio.Album, duration, token).ConfigureAwait(false);
        var best = records.FirstOrDefault();
        if (best is null)
        {
            return FetchResult.None;
        }

        if (best.Instrumental)
        {
            return new FetchResult(null, "lrclib", false, true);
        }

        var lyrics = LrcLibConverter.Convert(best, allowWordSync: true);
        if (lyrics is null)
        {
            return FetchResult.None;
        }

        if (save)
        {
            try
            {
                var saved = await _lyricManager.SaveLyricAsync(audio, lyrics.Format, lyrics.Text).ConfigureAwait(false);
                if (saved is not null)
                {
                    // Same as Jellyfin's own lyric upload: a quick refresh so the song picks up
                    // its new lyric file (and HasLyrics) right away.
                    _providerManager.QueueRefresh(
                        audio.Id,
                        new MetadataRefreshOptions(new DirectoryService(_fileSystem)) { MetadataRefreshMode = MetadataRefreshMode.ValidationOnly },
                        RefreshPriority.High);
                    _logger.LogInformation("Fancy Lyrics: saved LRCLIB lyrics for {Song} ({Kind}).", audio.Name, Describe(lyrics));
                    return new FetchResult(saved, "lrclib", true, false);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Fancy Lyrics: could not save LRCLIB lyrics for {Song}: {Message}", audio.Name, exception.Message);
            }
        }

        var parsed = Parse(lyrics);
        return parsed is null ? FetchResult.None : new FetchResult(parsed, "lrclib", false, false);
    }

    /// <summary>Parses with Jellyfin's own lyric parsers, so the result matches stored lyrics exactly.</summary>
    private LyricDto? Parse(LrcLibConverter.Lyrics lyrics)
    {
        var file = new LyricFile("lrclib." + lyrics.Format, lyrics.Text);
        foreach (var parser in _parsers)
        {
            var result = parser.ParseLyrics(file);
            if (result is not null && result.Lyrics.Count > 0)
            {
                return result;
            }
        }

        return null;
    }

    private static string Describe(LrcLibConverter.Lyrics lyrics)
        => lyrics.HasWordSync ? "word-synced" : lyrics.IsSynced ? "line-synced" : "plain";
}
