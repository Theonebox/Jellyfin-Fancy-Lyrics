using System.Text;
using Jellyfin.Data.Enums;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Lyrics;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.IO;
using MediaBrowser.Model.Lyrics;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>
/// Scheduled task: goes through every song and gets the best lyrics LRCLIB has for it:
/// word-timed, else line-timed, else plain. Songs without lyrics get them; songs with worse
/// lyrics are upgraded (configurable).
/// </summary>
/// <remarks>
/// Where lyrics end up matters. Jellyfin prefers a lyric file next to the music file over one in
/// its metadata folder, and an external file over lyrics embedded in the tags. So:
/// <list type="bullet">
/// <item>No lyrics, embedded lyrics, or lyrics this plugin downloaded before: saved through
/// Jellyfin (its metadata folder, or next to the music if the library saves lyrics with media).</item>
/// <item>A lyric file next to the music (probably the user's own): only replaced when "replace
/// lyric files in music folders" is on, and the old file is kept as a .bak.</item>
/// </list>
/// LRCLIB is asked one song at a time, with a gap between requests, and songs it couldn't improve
/// are not asked about again until the recheck period has passed.
/// </remarks>
public sealed class DownloadBestLyricsTask : IScheduledTask, IConfigurableScheduledTask
{
    public const string TaskKey = "FancyLyricsDownloadBestLyrics";

    private readonly ILibraryManager _libraryManager;
    private readonly ILyricManager _lyricManager;
    private readonly IProviderManager _providerManager;
    private readonly IFileSystem _fileSystem;
    private readonly LrcLibClient _client;
    private readonly LyricsScanStore _store;
    private readonly ILogger<DownloadBestLyricsTask> _logger;

    public DownloadBestLyricsTask(
        ILibraryManager libraryManager,
        ILyricManager lyricManager,
        IProviderManager providerManager,
        IFileSystem fileSystem,
        LrcLibClient client,
        LyricsScanStore store,
        ILogger<DownloadBestLyricsTask> logger)
    {
        _libraryManager = libraryManager;
        _lyricManager = lyricManager;
        _providerManager = providerManager;
        _fileSystem = fileSystem;
        _client = client;
        _store = store;
        _logger = logger;
    }

    public string Name => "Download best lyrics";

    public string Key => TaskKey;

    public string Description => "Fancy Lyrics: gets the best lyrics LRCLIB has for every song (word-timed, then line-timed, then plain), for songs without lyrics and, if enabled, to upgrade worse ones.";

    public string Category => "Fancy Lyrics";

    public bool IsHidden => false;

    public bool IsEnabled => true;

    public bool IsLogged => true;

    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
    {
        // Weekly, at night: lyrics rarely change, and LRCLIB is a free service.
        return new[]
        {
            new TaskTriggerInfo
            {
                Type = TaskTriggerInfoType.WeeklyTrigger,
                DayOfWeek = DayOfWeek.Sunday,
                TimeOfDayTicks = TimeSpan.FromHours(3).Ticks
            }
        };
    }

    public async Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var config = Plugin.Instance?.Configuration ?? new PluginConfiguration();
        var started = DateTime.UtcNow;
        var recheckAfter = TimeSpan.FromDays(Math.Clamp(config.LyricsTaskRecheckDays, 1, 365));

        var songs = _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { BaseItemKind.Audio },
            Recursive = true,
            IsVirtualItem = false
        }).OfType<Audio>().ToList();

        int done = 0, checkedCount = 0, added = 0, upgraded = 0, alreadyBest = 0, notFound = 0, skipped = 0, kept = 0, failed = 0;
        var cancelled = false;
        _logger.LogInformation("Fancy Lyrics: checking lyrics for {Count} songs.", songs.Count);

        foreach (var audio in songs)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }

            try
            {
                var current = await CurrentQuality(audio, cancellationToken).ConfigureAwait(false);
                var outcome = await ProcessAsync(audio, current, config, recheckAfter, cancellationToken).ConfigureAwait(false);
                switch (outcome)
                {
                    case Outcome.Added: added++; checkedCount++; break;
                    case Outcome.Upgraded: upgraded++; checkedCount++; break;
                    case Outcome.NotFound: notFound++; checkedCount++; break;
                    case Outcome.KeptFile: kept++; checkedCount++; break;
                    case Outcome.AlreadyBest: alreadyBest++; break;
                    default: skipped++; break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                cancelled = true;
                break;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or HttpRequestException or InvalidOperationException)
            {
                failed++;
                _logger.LogWarning("Fancy Lyrics: could not update lyrics for {Song}: {Message}", audio.Name, exception.Message);
            }

            done++;
            progress.Report(100.0 * done / Math.Max(1, songs.Count));

            // Save what was learned now and then, so a cancelled run isn't wasted.
            if (done % 50 == 0)
            {
                _store.Save();
            }
        }

        _store.Save();
        var summary = new LyricsScanStore.RunSummary(started, DateTime.UtcNow, songs.Count, checkedCount, added, upgraded, alreadyBest, notFound, skipped, kept, failed, cancelled);
        _store.SaveSummary(summary);
        _logger.LogInformation(
            "Fancy Lyrics: lyrics task {State}: {Songs} songs, asked LRCLIB about {Checked}; added {Added}, upgraded {Upgraded}, already best {Best}, nothing better found {NotFound}, kept your own files {Kept}, skipped {Skipped}, failed {Failed}.",
            cancelled ? "cancelled" : "finished",
            songs.Count,
            checkedCount,
            added,
            upgraded,
            alreadyBest,
            notFound,
            kept,
            skipped,
            failed);
        progress.Report(100);
    }

    private enum Outcome
    {
        Skipped,
        AlreadyBest,
        NotFound,
        Added,
        Upgraded,
        KeptFile
    }

    private async Task<Outcome> ProcessAsync(Audio audio, LyricsQuality current, PluginConfiguration config, TimeSpan recheckAfter, CancellationToken cancellationToken)
    {
        if (current == LyricsQuality.WordTimed)
        {
            return Outcome.AlreadyBest;
        }

        if (current > LyricsQuality.None && !config.LyricsTaskUpgrade)
        {
            return Outcome.Skipped;
        }

        // Asked recently and LRCLIB had nothing better than what the song has now: skip.
        var known = _store.Get(audio.Id);
        if (known is not null && DateTime.UtcNow - known.CheckedUtc < recheckAfter && (known.Best <= current || known.Best == LyricsQuality.Instrumental))
        {
            return Outcome.Skipped;
        }

        var artist = audio.Artists?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
            ?? audio.AlbumArtists?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        double? duration = audio.RunTimeTicks is > 0 ? TimeSpan.FromTicks(audio.RunTimeTicks.Value).TotalSeconds : null;
        var records = await LrcLibMatcher.FindAsync(_client, audio.Name, artist, audio.Album, duration, cancellationToken).ConfigureAwait(false);

        // The best record: the matcher ranks word-timed, then line-timed, then plain.
        LrcLibRecord? best = null;
        LrcLibConverter.Lyrics? lyrics = null;
        var bestQuality = LyricsQuality.None;
        foreach (var record in records)
        {
            if (record.Instrumental)
            {
                if (bestQuality == LyricsQuality.None)
                {
                    bestQuality = LyricsQuality.Instrumental;
                }

                continue;
            }

            var converted = LrcLibConverter.Convert(record, allowWordSync: true);
            var quality = converted is null ? LyricsQuality.None
                : converted.HasWordSync ? LyricsQuality.WordTimed
                : converted.IsSynced ? LyricsQuality.LineTimed
                : LyricsQuality.Plain;
            if (converted is not null && quality > bestQuality)
            {
                (best, lyrics, bestQuality) = (record, converted, quality);
            }
        }

        _store.Set(audio.Id, bestQuality);
        if (best is null || lyrics is null || bestQuality <= current)
        {
            return Outcome.NotFound;
        }

        var besideMusic = LyricFilesBesideMusic(audio);
        if (current > LyricsQuality.None && besideMusic.Count > 0)
        {
            if (!config.LyricsTaskReplaceMusicFolderFiles)
            {
                _logger.LogInformation("Fancy Lyrics: LRCLIB has better lyrics for {Song} ({Quality}), but its lyric file is next to the music; leaving it alone.", audio.Name, bestQuality);
                return Outcome.KeptFile;
            }

            ReplaceFilesBesideMusic(audio, besideMusic, lyrics);
        }
        else
        {
            await _lyricManager.SaveLyricAsync(audio, lyrics.Format, lyrics.Text).ConfigureAwait(false);
        }

        _providerManager.QueueRefresh(
            audio.Id,
            new MetadataRefreshOptions(new DirectoryService(_fileSystem)) { MetadataRefreshMode = MetadataRefreshMode.ValidationOnly },
            RefreshPriority.Low);
        _logger.LogInformation("Fancy Lyrics: {Action} lyrics for {Song}: {From} → {To}.", current == LyricsQuality.None ? "added" : "upgraded", audio.Name, current, bestQuality);
        return current == LyricsQuality.None ? Outcome.Added : Outcome.Upgraded;
    }

    private async Task<LyricsQuality> CurrentQuality(Audio audio, CancellationToken cancellationToken)
    {
        var lyrics = await _lyricManager.GetLyricsAsync(audio, cancellationToken).ConfigureAwait(false);
        return Quality(lyrics);
    }

    public static LyricsQuality Quality(LyricDto? lyrics)
    {
        if (lyrics?.Lyrics is not { Count: > 0 } lines || !lines.Any(line => !string.IsNullOrWhiteSpace(line.Text)))
        {
            return LyricsQuality.None;
        }

        if (lines.Any(line => line.Cues is { Count: > 0 }))
        {
            return LyricsQuality.WordTimed;
        }

        return lines.Any(line => line.Start is not null) ? LyricsQuality.LineTimed : LyricsQuality.Plain;
    }

    /// <summary>The song's lyric files that sit in its own folder (as opposed to Jellyfin's metadata folder).</summary>
    private static List<string> LyricFilesBesideMusic(Audio audio)
    {
        var folder = Path.GetDirectoryName(audio.Path);
        if (string.IsNullOrEmpty(folder) || audio.LyricFiles is null)
        {
            return new List<string>();
        }

        return audio.LyricFiles
            .Where(file => string.Equals(Path.GetDirectoryName(file), folder, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
            .ToList();
    }

    /// <summary>Replaces the lyric files next to the music, keeping each old one as a .bak copy.</summary>
    private void ReplaceFilesBesideMusic(Audio audio, List<string> existing, LrcLibConverter.Lyrics lyrics)
    {
        foreach (var file in existing)
        {
            var backup = file + ".bak";
            if (File.Exists(backup))
            {
                File.Delete(file); // An older backup already holds the user's original.
            }
            else
            {
                File.Move(file, backup);
            }
        }

        var target = Path.Combine(Path.GetDirectoryName(audio.Path)!, Path.GetFileNameWithoutExtension(audio.Path) + "." + lyrics.Format);
        File.WriteAllText(target, lyrics.Text, new UTF8Encoding(false));
        _logger.LogInformation("Fancy Lyrics: replaced the lyric file next to {Song} (old file kept as .bak).", audio.Name);
    }
}
