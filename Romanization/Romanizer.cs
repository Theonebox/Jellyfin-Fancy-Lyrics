using System.Globalization;
using System.Text;
using ICU4N.Text;
using Microsoft.Extensions.Logging;
using NMeCab.Specialized;

namespace Jellyfin.Plugin.FancyLyrics.Romanization;

/// <summary>Romanizes lyrics: Japanese, Korean, Chinese, and other non-Latin scripts.</summary>
/// <remarks>
/// The language is decided once per song, from all its text: any kana means Japanese (so a
/// line of only kanji is still read as Japanese), otherwise Hangul means Korean, Han means
/// Chinese, and any other non-Latin letters go through ICU's script transliteration.
/// <list type="bullet">
/// <item>Japanese: kanji readings from MeCab with the IPADIC dictionary (optional download);
/// without it only kana is romanized. Modified Hepburn, words separated like in romaji lyrics.</item>
/// <item>Chinese: Hanyu Pinyin with tone marks (ICU's Han-Latin; Mandarin readings).</item>
/// <item>Korean: Revised Romanization with the main sound changes (KoreanRomanizer).</item>
/// <item>Cyrillic: BGN/PCGN style (CyrillicRomanizer).</item>
/// <item>Others (Greek, Arabic, Hebrew, Thai...): ICU's Any-Latin.</item>
/// </list>
/// Jellyfin ships ICU4N itself (it uses it for search), so nothing extra is bundled for that.
/// </remarks>
public sealed class Romanizer : IDisposable
{
    private readonly JapaneseDictionary _dictionary;
    private readonly ILogger<Romanizer> _logger;
    private readonly object _taggerLock = new();
    private readonly Dictionary<string, Transliterator?> _transliterators = new(StringComparer.Ordinal);
    private MeCabIpaDicTagger? _tagger;
    private bool _taggerFailed;

    public Romanizer(JapaneseDictionary dictionary, ILogger<Romanizer> logger)
    {
        _dictionary = dictionary;
        _logger = logger;
        _dictionary.Changed += (_, _) => ResetTagger();
    }

    public sealed record Result(string? Language, bool KanjiReadings, IReadOnlyList<IReadOnlyList<string?>>? Lines);

    /// <summary>A row of lyrics, and for timed rows where each timed word sits in its text.</summary>
    public sealed record Row(string Text, IReadOnlyList<(int From, int To)>? Segments);

    /// <summary>
    /// Romanizes each row. A row without segments gives one string (null when there's nothing
    /// to romanize). A row with segments (its timed words) gives one string per segment:
    /// null = show the original word as is, "" = covered by the romanized word before it.
    /// </summary>
    public Result Romanize(IReadOnlyList<Row> rows)
    {
        var language = Detect(rows.Select(row => row.Text));
        if (language is null)
        {
            return new Result(null, false, null);
        }

        var kanjiReadings = language == "ja" && Tagger() is not null;
        var output = rows
            .Select(row => row.Segments is { Count: > 0 }
                ? RomanizeSegmented(row.Text, row.Segments, language)
                : (IReadOnlyList<string?>)new[] { RomanizeSegment(row.Text, language) })
            .ToList();
        return new Result(language, kanjiReadings, output);
    }

    /// <summary>
    /// Romanizes a timed row in context, then hands each romanized word to the timed segment it
    /// starts in. Readings depend on context (東京 is "tōkyō", not "higashi kyō"; Korean sound
    /// changes span syllables), so segments that are single characters can't be romanized alone.
    /// </summary>
    private IReadOnlyList<string?> RomanizeSegmented(string text, IReadOnlyList<(int From, int To)> segments, string language)
    {
        var valid = segments.All(s => s.From >= 0 && s.To <= text.Length && s.From < s.To);
        var groups = !valid || language == "zh"
            ? null // Pinyin is per character anyway.
            : language == "ja" && Tagger() is not null
                ? JapaneseGroups(text)
                : WhitespaceGroups(text, language);
        if (groups is null)
        {
            return segments
                .Select(s => valid ? RomanizeSegment(text[s.From..s.To], language) : null)
                .ToList();
        }

        var result = new string?[segments.Count];
        var assigned = new bool[segments.Count];
        foreach (var group in groups)
        {
            // The segment the group starts in (or the first one it overlaps) gets its romaji.
            var owner = -1;
            for (var i = 0; i < segments.Count; i++)
            {
                if (segments[i].From <= group.Start && group.Start < segments[i].To)
                {
                    owner = i;
                    break;
                }

                if (owner < 0 && segments[i].From < group.End && group.Start < segments[i].To)
                {
                    owner = i;
                }
            }

            if (owner < 0)
            {
                continue;
            }

            var piece = group.Romaji ?? text[group.Start..group.End];
            result[owner] = assigned[owner] && !string.IsNullOrEmpty(result[owner])
                ? result[owner] + (group.Punctuation ? string.Empty : " ") + piece
                : piece;
            assigned[owner] = true;

            // Other segments inside this group are covered by the owner's romaji.
            for (var i = owner + 1; i < segments.Count && segments[i].From < group.End; i++)
            {
                if (!assigned[i])
                {
                    result[i] = string.Empty;
                    assigned[i] = true;
                }
            }
        }

        // Segments that needed no romanization show the original word.
        for (var i = 0; i < segments.Count; i++)
        {
            var original = text[segments[i].From..segments[i].To];
            var isPunctuation = original.All(c => char.IsPunctuation(c) || char.IsSymbol(c));
            if (!NeedsRomanization(original) && !isPunctuation && !string.IsNullOrEmpty(result[i]))
            {
                result[i] = null;
            }
            else if (!string.IsNullOrEmpty(result[i]))
            {
                result[i] = Tidy(result[i]!);
            }
        }

        return result;
    }

    private sealed record Group(int Start, int End, string? Romaji, bool Punctuation);

    /// <summary>Words separated by spaces, each romanized as a whole (Korean sound changes work within words).</summary>
    private List<Group> WhitespaceGroups(string text, string language)
    {
        var groups = new List<Group>();
        var i = 0;
        while (i < text.Length)
        {
            if (char.IsWhiteSpace(text[i]))
            {
                i++;
                continue;
            }

            var start = i;
            while (i < text.Length && !char.IsWhiteSpace(text[i]))
            {
                i++;
            }

            groups.Add(new Group(start, i, RomanizeSegment(text[start..i], language), false));
        }

        return groups;
    }

    // ---------- language ----------

    private static string? Detect(IEnumerable<string> segments)
    {
        bool kana = false, hangul = false, han = false, cyrillic = false, otherScript = false;
        foreach (var segment in segments)
        {
            foreach (var c in segment)
            {
                if (KanaRomanizer.IsKana(c) && c != 'ー')
                {
                    kana = true;
                }
                else if (IsHangul(c))
                {
                    hangul = true;
                }
                else if (IsHan(c))
                {
                    han = true;
                }
                else if (c >= 'Ѐ' && c <= 'ӿ')
                {
                    cyrillic = true;
                }
                else if (char.IsLetter(c) && c > 'ɏ' && !IsLatinExtended(c))
                {
                    otherScript = true;
                }
            }
        }

        return kana ? "ja" : hangul ? "ko" : han ? "zh" : cyrillic ? "ru" : otherScript ? "other" : null;
    }

    private static bool IsHangul(char c) => (c >= '가' && c <= '힯') || (c >= 'ᄀ' && c <= 'ᇿ') || (c >= '㄰' && c <= '㆏');

    private static bool IsHan(char c) => (c >= '一' && c <= '鿿') || (c >= '㐀' && c <= '䶿') || (c >= '豈' && c <= '﫿') || c == '々';

    private static bool IsLatinExtended(char c) => (c >= 'Ḁ' && c <= 'ỿ') || (c >= 'Ⱡ' && c <= 'Ɀ') || (c >= '꜠' && c <= 'ꟿ');

    private static bool NeedsRomanization(string text)
        => text.Any(c => KanaRomanizer.IsKana(c) || IsHangul(c) || IsHan(c) || (char.IsLetter(c) && c > 'ɏ' && !IsLatinExtended(c)));

    // ---------- segments ----------

    private string? RomanizeSegment(string segment, string language)
    {
        if (string.IsNullOrWhiteSpace(segment) || !NeedsRomanization(segment))
        {
            return null;
        }

        try
        {
            var result = language switch
            {
                "ja" => Japanese(segment),
                "zh" => Transliterate("Han-Latin; Any-Latin; NFC", segment),
                "ko" => Korean(segment),
                // BGN/PCGN ("Snezhnaya") reads more naturally than ICU's default ISO 9 ("Snežnaâ").
                "ru" => CyrillicRomanizer.ToLatin(segment),
                _ => Transliterate("Any-Latin; NFC", segment)
            };
            result = Tidy(result);
            return string.IsNullOrWhiteSpace(result) || result == segment.Trim() ? null : result;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            _logger.LogDebug(exception, "Fancy Lyrics: could not romanize a segment.");
            return null;
        }
    }

    private string Korean(string text)
    {
        // Revised Romanization with sound changes; ICU handles any non-Hangul leftovers (hanja).
        var latin = KoreanRomanizer.ToLatin(text);
        return NeedsRomanization(latin) ? Transliterate("Any-Latin; NFC", latin) : latin;
    }

    private string Japanese(string text)
    {
        var tagger = Tagger();
        if (tagger is null)
        {
            // No dictionary: kana only, kanji stays as it is.
            var kanaOnly = new StringBuilder();
            foreach (var c in KanaRomanizer.ToRomaji(text))
            {
                kanaOnly.Append(JapanesePunctuation(c.ToString()));
            }

            return kanaOnly.ToString();
        }

        var output = new StringBuilder();
        foreach (var group in JapaneseGroups(text))
        {
            if (group.Punctuation)
            {
                TrimEndSpace(output);
            }
            else
            {
                AppendSpace(output);
            }

            output.Append(group.Romaji);
        }

        return output.ToString();
    }

    /// <summary>
    /// MeCab's words with their place in the text. Nodes are grouped into words (auxiliaries and
    /// suffixes join the word before them: "tabemashita", "kimitachi"), and each word is
    /// romanized as a whole, so a small っ at the end of one node doubles the next node's
    /// consonant ("matte", not "mate").
    /// </summary>
    private List<Group> JapaneseGroups(string text)
    {
        var tagger = Tagger()!;
        MeCabIpaDicNode[] nodes;
        lock (_taggerLock)
        {
            nodes = tagger.Parse(text);
        }

        var groups = new List<Group>();
        var word = new StringBuilder();
        int wordStart = -1, wordEnd = -1;
        var position = 0;

        void Flush()
        {
            if (word.Length > 0 && wordStart >= 0)
            {
                groups.Add(new Group(wordStart, wordEnd, KanaRomanizer.ToRomaji(word.ToString()), false));
            }

            word.Clear();
            wordStart = -1;
        }

        foreach (var node in nodes)
        {
            var surface = node.Surface ?? string.Empty;
            if (surface.Length == 0)
            {
                continue;
            }

            // MeCab drops whitespace; keep the line's own word breaks.
            var at = text.IndexOf(surface, position, StringComparison.Ordinal);
            if (at < 0)
            {
                continue;
            }

            if (at > position && text[position..at].Any(char.IsWhiteSpace))
            {
                Flush();
            }

            position = at + surface.Length;

            if (IsPunctuation(node, surface))
            {
                Flush();
                groups.Add(new Group(at, position, JapanesePunctuation(surface), true));
                continue;
            }

            if (!AttachesToPrevious(node))
            {
                Flush();
            }

            if (wordStart < 0)
            {
                wordStart = at;
            }

            wordEnd = position;
            word.Append(NodeKana(node, surface));
        }

        Flush();
        return groups;
    }

    /// <summary>The node as spoken, in katakana (non-Japanese text is kept as written).</summary>
    private static string NodeKana(MeCabIpaDicNode node, string surface)
    {
        if (!surface.Any(c => KanaRomanizer.IsKana(c) || IsHan(c)))
        {
            return surface; // Latin, numbers, symbols.
        }

        // Pronunciation gives particles as spoken (は → ワ) and long vowels as ー.
        return Usable(node.Pronounciation) ?? Usable(node.Reading) ?? surface;
    }

    private static string? Usable(string? reading) => string.IsNullOrEmpty(reading) || reading == "*" ? null : reading;

    private static bool AttachesToPrevious(MeCabIpaDicNode node)
    {
        var pos = node.PartsOfSpeech;
        var sub = node.PartsOfSpeechSection1;
        return pos == "助動詞"
            || sub == "接尾"
            || (pos == "助詞" && sub == "接続助詞" && node.Surface is "て" or "で");
    }

    private static bool IsPunctuation(MeCabIpaDicNode node, string surface)
        => node.PartsOfSpeech == "記号" || surface.All(c => char.IsPunctuation(c) || char.IsSymbol(c));

    private static string JapanesePunctuation(string surface) => surface switch
    {
        "、" => ", ",
        "。" => ". ",
        "！" => "! ",
        "？" => "? ",
        "「" or "『" => " \"",
        "」" or "』" => "\" ",
        "…" or "‥" => "... ",
        "〜" or "～" => "~",
        "・" => " ",
        _ => surface
    };

    private static void AppendSpace(StringBuilder output)
    {
        if (output.Length > 0 && output[^1] != ' ')
        {
            output.Append(' ');
        }
    }

    private static void TrimEndSpace(StringBuilder output)
    {
        while (output.Length > 0 && output[^1] == ' ')
        {
            output.Length--;
        }
    }

    /// <summary>Collapses spaces and converts full-width punctuation that transliteration leaves.</summary>
    private static string Tidy(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC);
        var output = new StringBuilder(normalized.Length);
        foreach (var c in normalized)
        {
            if (char.IsWhiteSpace(c))
            {
                if (output.Length > 0 && output[^1] != ' ')
                {
                    output.Append(' ');
                }
            }
            else
            {
                output.Append(c);
            }
        }

        return output.ToString().Trim().Normalize(NormalizationForm.FormC);
    }

    // ---------- engines ----------

    private string Transliterate(string id, string text)
    {
        Transliterator? transliterator;
        lock (_transliterators)
        {
            if (!_transliterators.TryGetValue(id, out transliterator))
            {
                try
                {
                    transliterator = Transliterator.GetInstance(id);
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
                {
                    _logger.LogWarning("Fancy Lyrics: transliterator {Id} is unavailable: {Message}", id, exception.Message);
                    transliterator = null;
                }

                _transliterators[id] = transliterator;
            }
        }

        if (transliterator is null)
        {
            return text;
        }

        // ICU transliterators aren't thread-safe.
        lock (transliterator)
        {
            return transliterator.Transliterate(text);
        }
    }

    private MeCabIpaDicTagger? Tagger()
    {
        lock (_taggerLock)
        {
            if (_tagger is not null || _taggerFailed || !_dictionary.IsInstalled)
            {
                return _tagger;
            }

            try
            {
                _tagger = MeCabIpaDicTagger.Create(_dictionary.Folder);
                _logger.LogInformation("Fancy Lyrics: Japanese dictionary loaded.");
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                _taggerFailed = true;
                _logger.LogWarning("Fancy Lyrics: could not load the Japanese dictionary: {Message}", exception.Message);
            }

            return _tagger;
        }
    }

    private void ResetTagger()
    {
        lock (_taggerLock)
        {
            _tagger?.Dispose();
            _tagger = null;
            _taggerFailed = false;
        }
    }

    public void Dispose() => ResetTagger();
}
