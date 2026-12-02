using System.Text;

namespace Jellyfin.Plugin.FancyLyrics.Romanization;

/// <summary>
/// Hangul → Revised Romanization of Korean, with the sound changes that matter most when
/// reading lyrics aloud.
/// </summary>
/// <remarks>
/// Rules applied between syllables of the same word (spaces break words):
/// <list type="bullet">
/// <item>Linking: a final consonant before a silent ㅇ moves over (별이 → byeori).</item>
/// <item>Nasalization: ㄱ/ㄷ/ㅂ-type finals before ㄴ/ㅁ become ng/n/m (빛나 → binna).</item>
/// <item>Liquidization: ㄴ+ㄹ and ㄹ+ㄴ become ll (신라 → silla); ㄹ+ㄹ is ll.</item>
/// <item>ㄹ is r before a vowel and l elsewhere; ㅎ is dropped before a vowel (좋아 → joa).</item>
/// </list>
/// Rarer rules (tensing, palatalization, aspiration with ㅎ) are not applied.
/// </remarks>
public static class KoreanRomanizer
{
    private const int Base = 0xAC00;
    private const int Last = 0xD7A3;

    private static readonly string[] Initials = { "g", "kk", "n", "d", "tt", "r", "m", "b", "pp", "s", "ss", "", "j", "jj", "ch", "k", "t", "p", "h" };

    private static readonly string[] Vowels = { "a", "ae", "ya", "yae", "eo", "e", "yeo", "ye", "o", "wa", "wae", "oe", "yo", "u", "wo", "we", "wi", "yu", "eu", "ui", "i" };

    // Final consonant indexes (0 = none): ㄱ ㄲ ㄳ ㄴ ㄵ ㄶ ㄷ ㄹ ㄺ ㄻ ㄼ ㄽ ㄾ ㄿ ㅀ ㅁ ㅂ ㅄ ㅅ ㅆ ㅇ ㅈ ㅊ ㅋ ㅌ ㅍ ㅎ
    // Each final as written at the end of a word (its neutralized sound).
    private static readonly string[] FinalSounds = { "", "k", "k", "k", "n", "n", "n", "t", "l", "k", "m", "l", "l", "l", "p", "l", "m", "p", "p", "t", "t", "ng", "t", "t", "k", "t", "p", "t" };

    // What a final becomes when it links onto a following silent ㅇ: (stays behind, moves over).
    private static readonly (string Stay, string Move)[] Linking =
    {
        ("", ""), ("", "g"), ("", "kk"), ("k", "s"), ("", "n"), ("n", "j"), ("", "n"), ("", "d"), ("", "r"), ("l", "g"), ("l", "m"),
        ("l", "b"), ("l", "s"), ("l", "t"), ("l", "p"), ("", "r"), ("", "m"), ("", "b"), ("p", "s"), ("", "s"), ("", "ss"), ("ng", ""),
        ("", "j"), ("", "ch"), ("", "k"), ("", "t"), ("", "p"), ("", "")
    };

    public static bool IsSyllable(char c) => c >= Base && c <= Last;

    public static string ToLatin(string text)
    {
        var output = new StringBuilder(text.Length * 3);
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (!IsSyllable(c))
            {
                output.Append(c);
                continue;
            }

            var (initial, vowel, final) = Split(c);
            var next = i + 1 < text.Length && IsSyllable(text[i + 1]) ? Split(text[i + 1]) : ((int, int, int)?)null;

            // This syllable's initial may already have been decided by the previous final.
            if (!AppendedInitial(output, text, i, initial))
            {
                output.Append(Initials[initial]);
            }

            output.Append(Vowels[vowel]);

            if (final == 0)
            {
                continue;
            }

            if (next is null)
            {
                output.Append(FinalSounds[final]);
                continue;
            }

            var nextInitial = next.Value.Item1;
            output.Append(FinalBefore(final, nextInitial));
        }

        return output.ToString();
    }

    private static (int Initial, int Vowel, int Final) Split(char c)
    {
        var index = c - Base;
        return (index / (21 * 28), index % (21 * 28) / 28, index % 28);
    }

    // The previous syllable's final decides how this initial is written in a few cases.
    private static bool AppendedInitial(StringBuilder output, string text, int i, int initial)
    {
        if (i == 0 || !IsSyllable(text[i - 1]))
        {
            if (initial == 5)
            {
                // ㄹ at the start of a word: "r" (Revised Romanization).
                output.Append('r');
                return true;
            }

            return false;
        }

        var previousFinal = Split(text[i - 1]).Final;
        if (previousFinal == 0)
        {
            return false;
        }

        // Silent ㅇ: the previous final moves over (written by FinalBefore as its "move" part).
        if (initial == 11)
        {
            output.Append(Linking[previousFinal].Move);
            return true;
        }

        // ㄹ after ㄹ or ㄴ: ll (the first l was written by FinalBefore).
        if (initial == 5 && (previousFinal == 8 || previousFinal == 4))
        {
            output.Append('l');
            return true;
        }

        // ㄴ after ㄹ: ll.
        if (initial == 2 && previousFinal == 8)
        {
            output.Append('l');
            return true;
        }

        // ㄹ after other consonants becomes n (심리 → simni, 독립 → dongnip).
        if (initial == 5)
        {
            output.Append('n');
            return true;
        }

        return false;
    }

    private static string FinalBefore(int final, int nextInitial)
    {
        // Before a silent ㅇ the final links over; only its "stay" part is written here.
        if (nextInitial == 11)
        {
            // ㅎ final before a vowel is silent (좋아 → joa).
            return final == 27 ? string.Empty : Linking[final].Stay;
        }

        var sound = FinalSounds[final];

        // Nasalization before ㄴ, ㅁ, and before ㄹ (which then becomes n).
        if (nextInitial is 2 or 6 or 5)
        {
            switch (sound)
            {
                case "k": return "ng";
                case "t": return "n";
                case "p": return "m";
            }
        }

        // ㄴ before ㄹ: ll (the second l is written by the next syllable).
        if (final == 4 && nextInitial == 5)
        {
            return "l";
        }

        return sound;
    }
}
