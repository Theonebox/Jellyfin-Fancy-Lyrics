using System.Globalization;
using System.Text;
using MediaBrowser.Controller.Lyrics;
using MediaBrowser.Model.Lyrics;
using MediaBrowser.Model.Providers;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>
/// LRCLIB as a Jellyfin lyric downloader. Jellyfin discovers it from the plugin, so it shows up
/// in each music library's "Lyric downloaders" settings, in the "Download missing lyrics"
/// scheduled task and in the item's "Search lyrics" dialog, like any other lyric source.
/// Word-timed LRCLIB lyrics are stored as enhanced LRC, so Jellyfin keeps the word timing.
/// </summary>
public sealed class LrcLibLyricProvider : ILyricProvider
{
    public const string ProviderName = "LRCLIB (Fancy Lyrics)";

    private readonly LrcLibClient _client;
    private readonly ILogger<LrcLibLyricProvider> _logger;

    public LrcLibLyricProvider(LrcLibClient client, ILogger<LrcLibLyricProvider> logger)
    {
        _client = client;
        _logger = logger;
    }

    public string Name => ProviderName;

    public async Task<IEnumerable<RemoteLyricInfo>> SearchAsync(LyricSearchRequest request, CancellationToken cancellationToken)
    {
        var artist = request.ArtistNames?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name))
            ?? request.AlbumArtistsNames?.FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
        double? duration = request.Duration is > 0 ? TimeSpan.FromTicks(request.Duration.Value).TotalSeconds : null;

        var records = await LrcLibMatcher.FindAsync(_client, request.SongName, artist, request.AlbumName, duration, cancellationToken)
            .ConfigureAwait(false);

        var results = new List<RemoteLyricInfo>();
        foreach (var record in records)
        {
            var lyrics = LrcLibConverter.Convert(record, allowWordSync: true);
            if (lyrics is not null)
            {
                results.Add(ToRemoteInfo(record, lyrics));
            }
        }

        _logger.LogDebug("LRCLIB: {Count} result(s) for {Song}.", results.Count, request.SongName);
        return results;
    }

    public async Task<LyricResponse?> GetLyricsAsync(string id, CancellationToken cancellationToken)
    {
        if (!long.TryParse(id, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lrclibId))
        {
            return null;
        }

        var record = await _client.GetByIdAsync(lrclibId, cancellationToken).ConfigureAwait(false);
        var lyrics = record is null ? null : LrcLibConverter.Convert(record, allowWordSync: true);
        return lyrics is null ? null : ToResponse(lyrics);
    }

    private RemoteLyricInfo ToRemoteInfo(LrcLibRecord record, LrcLibConverter.Lyrics lyrics)
    {
        return new RemoteLyricInfo
        {
            Id = record.Id.ToString(CultureInfo.InvariantCulture),
            ProviderName = Name,
            Metadata = new LyricMetadata
            {
                Title = record.TrackName,
                Artist = record.ArtistName,
                Album = record.AlbumName,
                Length = record.Duration is > 0 ? TimeSpan.FromSeconds(record.Duration.Value).Ticks : null,
                IsSynced = lyrics.IsSynced
            },
            Lyrics = ToResponse(lyrics)
        };
    }

    private static LyricResponse ToResponse(LrcLibConverter.Lyrics lyrics)
    {
        return new LyricResponse
        {
            Format = lyrics.Format,
            Stream = new MemoryStream(Encoding.UTF8.GetBytes(lyrics.Text))
        };
    }
}
