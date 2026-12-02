namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>Finds the LRCLIB records that match a song.</summary>
public static class LrcLibMatcher
{
    /// <summary>Search results must be within this many seconds of the song's length.</summary>
    private const double DurationTolerance = 3;

    private const int MaxResults = 5;

    /// <summary>
    /// The best matches first: an exact lookup (title, artist, album, length) when possible,
    /// otherwise a search on title and artist, filtered by length and ranked word-timed, then
    /// line-timed, then plain. Instrumental records are included so callers can tell
    /// "instrumental" apart from "not found".
    /// </summary>
    public static async Task<IReadOnlyList<LrcLibRecord>> FindAsync(
        LrcLibClient client,
        string? track,
        string? artist,
        string? album,
        double? durationSeconds,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(track))
        {
            return Array.Empty<LrcLibRecord>();
        }

        var hasDuration = durationSeconds is > 0;
        if (!string.IsNullOrWhiteSpace(artist) && hasDuration)
        {
            var exact = await client.GetAsync(track, artist, album, durationSeconds!.Value, cancellationToken).ConfigureAwait(false);
            if (exact is not null && (exact.Instrumental || HasLyrics(exact)))
            {
                return new[] { exact };
            }
        }

        var results = await client.SearchAsync(track, artist, cancellationToken).ConfigureAwait(false);
        return results
            .Where(record => record.Instrumental || HasLyrics(record))
            .Where(record => !hasDuration || record.Duration is null || Math.Abs(record.Duration.Value - durationSeconds!.Value) <= DurationTolerance)
            .OrderByDescending(Rank)
            .ThenBy(record => hasDuration && record.Duration is not null ? Math.Abs(record.Duration.Value - durationSeconds!.Value) : 0)
            .Take(MaxResults)
            .ToList();
    }

    private static bool HasLyrics(LrcLibRecord record)
        => !string.IsNullOrWhiteSpace(record.SyncedLyrics) || !string.IsNullOrWhiteSpace(record.PlainLyrics) || record.HasWordSync;

    private static int Rank(LrcLibRecord record)
        => record.HasWordSync ? 3 : !string.IsNullOrWhiteSpace(record.SyncedLyrics) ? 2 : record.Instrumental ? 0 : 1;
}
