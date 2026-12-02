using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.FancyLyrics;

/// <summary>
/// Fancy Lyrics settings. The client script reads them through FancyLyrics/ClientConfig.
/// </summary>
public class PluginConfiguration : BasePluginConfiguration
{
    /// <summary>Replace the built-in lyrics page with the Fancy Lyrics view.</summary>
    public bool EnableFancyLyrics { get; set; } = true;

    /// <summary>Blurred, slowly moving album-art background.</summary>
    public bool EnableDynamicBackground { get; set; } = true;

    /// <summary>Highlight word by word when the lyrics have word timing (enhanced LRC).</summary>
    public bool EnableWordSync { get; set; } = true;

    /// <summary>
    /// For line-timed lyrics, estimate when each word is sung (from syllables and the time until
    /// the next line) so they fill word by word too. Needs <see cref="EnableWordSync"/>.
    /// </summary>
    public bool EnableEstimatedWordSync { get; set; } = true;

    /// <summary>Show a pulsing "..." during long instrumental breaks.</summary>
    public bool EnableInterludeDots { get; set; } = true;

    /// <summary>
    /// Duet layout (voice markers such as "v1:"/"v2:" put the second singer on the right) and
    /// backing vocals ("(...)" parts) as a smaller row under the main line.
    /// </summary>
    public bool EnableVocalLayout { get; set; } = true;

    /// <summary>
    /// When a song has no lyrics, the lyrics view asks LRCLIB (lrclib.net) for them. This sends
    /// the song's title, artist, album and length to LRCLIB.
    /// </summary>
    public bool EnableLrcLib { get; set; } = true;

    /// <summary>Keep lyrics found on LRCLIB in the library, so they're there next time.</summary>
    public bool SaveLrcLibLyrics { get; set; } = true;

    /// <summary>
    /// "Download best lyrics" task: also replace lyrics that are worse than what LRCLIB has
    /// (plain → timed, line-timed → word-timed), not only fill in songs without lyrics.
    /// </summary>
    public bool LyricsTaskUpgrade { get; set; } = true;

    /// <summary>
    /// "Download best lyrics" task: allow replacing lyric files that sit next to the music files
    /// (usually your own). The old file is kept as a .bak copy. Off by default.
    /// </summary>
    public bool LyricsTaskReplaceMusicFolderFiles { get; set; }

    /// <summary>"Download best lyrics" task: ask LRCLIB again about a song after this many days.</summary>
    public int LyricsTaskRecheckDays { get; set; } = 30;

    /// <summary>
    /// Offer romanization (Japanese, Korean, Chinese, Cyrillic...) under non-Latin lyrics. Users
    /// switch it on or off in the lyrics view; this makes it available at all.
    /// </summary>
    public bool EnableRomanization { get; set; } = true;

    /// <summary>
    /// Whether every signed-in user may save a song's lyric timing offset (it applies to
    /// everyone). Off: only administrators can save; others can still preview but not save.
    /// </summary>
    public bool AllowUsersToSetOffsets { get; set; } = true;
}
