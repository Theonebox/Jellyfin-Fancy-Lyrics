using System.Text;

namespace Jellyfin.Plugin.FancyLyrics.Romanization;

/// <summary>
/// Cyrillic → Latin in the readable BGN/PCGN style ("Snezhnaya doroga"), rather than ISO 9
/// ("Snežnaâ"). Covers Russian, plus the extra letters of Ukrainian, Belarusian, Serbian and
/// Macedonian. (The ICU build Jellyfin ships has no BGN transliterator.)
/// </summary>
public static class CyrillicRomanizer
{
    private static readonly Dictionary<char, string> Table = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "yo", ['ж'] = "zh",
        ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o",
        ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "kh", ['ц'] = "ts",
        ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "shch", ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu",
        ['я'] = "ya",
        // Ukrainian and Belarusian.
        ['і'] = "i", ['ї'] = "yi", ['є'] = "ye", ['ґ'] = "g", ['ў'] = "w",
        // Serbian and Macedonian.
        ['ђ'] = "dj", ['ј'] = "j", ['љ'] = "lj", ['њ'] = "nj", ['ћ'] = "ć", ['џ'] = "dž", ['ѓ'] = "gj", ['ќ'] = "kj", ['ѕ'] = "dz"
    };

    private const string Vowels = "аеёиоуыэюяіїєaeiouy";

    public static bool IsCyrillic(char c) => c >= 'Ѐ' && c <= 'ӿ';

    public static string ToLatin(string text)
    {
        var output = new StringBuilder(text.Length * 2);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var lower = char.ToLowerInvariant(c);
            if (!Table.TryGetValue(lower, out var latin))
            {
                output.Append(c);
                continue;
            }

            // е is "ye" at the start of a word and after a vowel or ъ/ь (BGN/PCGN).
            if (lower == 'е')
            {
                var previous = i > 0 ? char.ToLowerInvariant(text[i - 1]) : ' ';
                if (!char.IsLetter(previous) || Vowels.Contains(previous, StringComparison.Ordinal) || previous is 'ъ' or 'ь')
                {
                    latin = "ye";
                }
            }

            if (latin.Length > 0 && char.IsUpper(c))
            {
                // All caps stays all caps ("МЫ" → "MY"); otherwise only the first letter.
                var nextIsUpper = i + 1 < text.Length && char.IsUpper(text[i + 1]);
                latin = nextIsUpper ? latin.ToUpperInvariant() : char.ToUpperInvariant(latin[0]) + latin[1..];
            }

            output.Append(latin);
        }

        return output.ToString();
    }
}
