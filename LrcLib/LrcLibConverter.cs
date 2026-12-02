using System.Globalization;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace Jellyfin.Plugin.FancyLyrics.LrcLib;

/// <summary>Turns an LRCLIB record into lyrics Jellyfin can store and parse.</summary>
/// <remarks>
/// Best first: word-timed lyrics (from the YAML Lyricsfile) become enhanced LRC, which
/// Jellyfin's LRC parser turns into per-word cues; then line-synced LRC; then plain text.
/// </remarks>
public static class LrcLibConverter
{
    public sealed record Lyrics(string Format, string Text, bool IsSynced, bool HasWordSync);

    public static Lyrics? Convert(LrcLibRecord record, bool allowWordSync)
    {
        if (record.Instrumental)
        {
            return null;
        }

        if (allowWordSync && record.HasWordSync && !string.IsNullOrWhiteSpace(record.Lyricsfile))
        {
            var enhanced = TryConvertLyricsfile(record.Lyricsfile);
            if (enhanced is not null)
            {
                return new Lyrics("lrc", enhanced, true, true);
            }
        }

        if (!string.IsNullOrWhiteSpace(record.SyncedLyrics))
        {
            return new Lyrics("lrc", record.SyncedLyrics, true, false);
        }

        if (!string.IsNullOrWhiteSpace(record.PlainLyrics))
        {
            return new Lyrics("txt", record.PlainLyrics, false, false);
        }

        return null;
    }

    /// <summary>
    /// Lyricsfile YAML → enhanced LRC. The structure (not formally documented by LRCLIB):
    /// <c>lines[]</c> with <c>text</c>, <c>start_ms</c>, <c>end_ms</c> and <c>words[]</c> of
    /// <c>text</c> (including its trailing space) and <c>start_ms</c>.
    /// Returns null when there's nothing usable, so the caller falls back to line timing.
    /// </summary>
    public static string? TryConvertLyricsfile(string yaml)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(yaml));
            if (stream.Documents.Count == 0
                || stream.Documents[0].RootNode is not YamlMappingNode root
                || !root.Children.TryGetValue(new YamlScalarNode("lines"), out var linesNode)
                || linesNode is not YamlSequenceNode lines)
            {
                return null;
            }

            var output = new StringBuilder();
            var wordCount = 0;
            foreach (var lineNode in lines.Children.OfType<YamlMappingNode>())
            {
                var start = Number(lineNode, "start_ms");
                if (start is null)
                {
                    continue;
                }

                var end = Number(lineNode, "end_ms");
                output.Append('[').Append(Timestamp(start.Value)).Append(']');

                var words = Child(lineNode, "words") as YamlSequenceNode;
                var timedWords = words?.Children.OfType<YamlMappingNode>()
                    .Select(word => (Text: Text(word, "text") ?? string.Empty, Start: Number(word, "start_ms")))
                    .Where(word => word.Start is not null && word.Text.Length > 0)
                    .ToList();

                if (timedWords is { Count: > 0 })
                {
                    foreach (var word in timedWords)
                    {
                        output.Append('<').Append(Timestamp(word.Start!.Value)).Append('>').Append(Clean(word.Text));
                        wordCount++;
                    }

                    if (end is not null)
                    {
                        // Closing timestamp: when the last word ends.
                        output.Append('<').Append(Timestamp(end.Value)).Append('>');
                    }
                }
                else
                {
                    output.Append(Clean(Text(lineNode, "text") ?? string.Empty));
                }

                output.Append('\n');
            }

            return wordCount > 0 ? output.ToString() : null;
        }
        catch (Exception exception) when (exception is YamlDotNet.Core.YamlException or FormatException or InvalidOperationException)
        {
            return null;
        }
    }

    private static YamlNode? Child(YamlMappingNode node, string key)
        => node.Children.TryGetValue(new YamlScalarNode(key), out var value) ? value : null;

    private static string? Text(YamlMappingNode node, string key)
        => (Child(node, key) as YamlScalarNode)?.Value;

    private static long? Number(YamlMappingNode node, string key)
        => long.TryParse(Text(node, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>Angle and square brackets would be read as timestamps; line breaks would split the line.</summary>
    private static string Clean(string text)
        => text.Replace('<', '‹').Replace('>', '›').Replace('[', '(').Replace(']', ')').Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>mm:ss.xx, the timestamp form every LRC parser understands.</summary>
    private static string Timestamp(long ms)
    {
        ms = Math.Max(0, ms);
        var minutes = ms / 60000;
        var seconds = ms % 60000 / 1000;
        var hundredths = ms % 1000 / 10;
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}.{2:00}", minutes, seconds, hundredths);
    }
}
