using System.Text;

namespace Jellyfin.Plugin.FancyLyrics.Romanization;

/// <summary>Kana → romaji in modified Hepburn (the style used for song lyrics), e.g. "tōkyō".</summary>
/// <remarks>
/// Works on pronunciation: particles must already be in their spoken form (MeCab's pronunciation
/// gives ワ for the particle は), and long vowels written with ー become macrons. Without MeCab
/// (kana only, no dictionary), は stays "ha".
/// </remarks>
public static class KanaRomanizer
{
    private static readonly Dictionary<string, string> Table = BuildTable();

    public static bool IsKana(char c) => (c >= 'ぁ' && c <= 'ゖ') || (c >= 'ァ' && c <= 'ヺ') || c == 'ー' || c == 'ゝ' || c == 'ゞ' || c == 'ヽ' || c == 'ヾ';

    /// <summary>Converts the kana in <paramref name="text"/>; everything else is kept.</summary>
    public static string ToRomaji(string text)
    {
        var katakana = ToKatakana(text);
        var output = new StringBuilder(katakana.Length * 2);
        var doubleNext = false;
        var lastWasN = false;

        for (var i = 0; i < katakana.Length; i++)
        {
            var c = katakana[i];

            if (c == 'ッ')
            {
                doubleNext = true;
                lastWasN = false;
                continue;
            }

            if (c == 'ー')
            {
                AddMacron(output);
                lastWasN = false;
                continue;
            }

            // Two-kana combinations first (キャ, シュ, ファ...), then single kana.
            string? romaji = null;
            if (i + 1 < katakana.Length && Table.TryGetValue(katakana.Substring(i, 2), out var pair))
            {
                romaji = pair;
                i++;
            }
            else if (Table.TryGetValue(c.ToString(), out var single))
            {
                romaji = single;
            }

            if (romaji is null)
            {
                doubleNext = false;
                lastWasN = false;
                output.Append(c);
                continue;
            }

            if (doubleNext)
            {
                // っち → tchi, っか → kka.
                output.Append(romaji.StartsWith("ch", StringComparison.Ordinal) ? 't' : romaji[0]);
                doubleNext = false;
            }

            // ン before a vowel or y is written n' (kin'en), so it isn't read as "ne"/"nya".
            if (lastWasN && romaji.Length > 0 && "aiueoy".Contains(romaji[0], StringComparison.Ordinal))
            {
                output.Append('\'');
            }

            output.Append(romaji);
            lastWasN = c == 'ン';
        }

        return output.ToString();
    }

    public static string ToKatakana(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] >= 'ぁ' && chars[i] <= 'ゖ')
            {
                chars[i] = (char)(chars[i] + 0x60);
            }
        }

        return new string(chars);
    }

    private static void AddMacron(StringBuilder output)
    {
        if (output.Length == 0)
        {
            return;
        }

        var macron = output[^1] switch
        {
            'a' => 'ā',
            'i' => 'ī',
            'u' => 'ū',
            'e' => 'ē',
            'o' => 'ō',
            _ => '\0'
        };
        if (macron != '\0')
        {
            output[^1] = macron;
        }
    }

    private static Dictionary<string, string> BuildTable()
    {
        var table = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string kana, string romaji) => table[kana] = romaji;

        string[] rows =
        {
            "ア a", "イ i", "ウ u", "エ e", "オ o",
            "カ ka", "キ ki", "ク ku", "ケ ke", "コ ko", "ガ ga", "ギ gi", "グ gu", "ゲ ge", "ゴ go",
            "サ sa", "シ shi", "ス su", "セ se", "ソ so", "ザ za", "ジ ji", "ズ zu", "ゼ ze", "ゾ zo",
            "タ ta", "チ chi", "ツ tsu", "テ te", "ト to", "ダ da", "ヂ ji", "ヅ zu", "デ de", "ド do",
            "ナ na", "ニ ni", "ヌ nu", "ネ ne", "ノ no",
            "ハ ha", "ヒ hi", "フ fu", "ヘ he", "ホ ho", "バ ba", "ビ bi", "ブ bu", "ベ be", "ボ bo",
            "パ pa", "ピ pi", "プ pu", "ペ pe", "ポ po",
            "マ ma", "ミ mi", "ム mu", "メ me", "モ mo",
            "ヤ ya", "ユ yu", "ヨ yo",
            "ラ ra", "リ ri", "ル ru", "レ re", "ロ ro",
            "ワ wa", "ヰ i", "ヱ e", "ヲ o", "ン n", "ヴ vu",
            "ァ a", "ィ i", "ゥ u", "ェ e", "ォ o", "ャ ya", "ュ yu", "ョ yo", "ヮ wa", "ヵ ka", "ヶ ke",
            // Contracted sounds.
            "キャ kya", "キュ kyu", "キョ kyo", "ギャ gya", "ギュ gyu", "ギョ gyo",
            "シャ sha", "シュ shu", "ショ sho", "シェ she", "ジャ ja", "ジュ ju", "ジョ jo", "ジェ je",
            "チャ cha", "チュ chu", "チョ cho", "チェ che", "ヂャ ja", "ヂュ ju", "ヂョ jo",
            "ニャ nya", "ニュ nyu", "ニョ nyo", "ヒャ hya", "ヒュ hyu", "ヒョ hyo",
            "ビャ bya", "ビュ byu", "ビョ byo", "ピャ pya", "ピュ pyu", "ピョ pyo",
            "ミャ mya", "ミュ myu", "ミョ myo", "リャ rya", "リュ ryu", "リョ ryo",
            // Sounds from loanwords.
            "ファ fa", "フィ fi", "フェ fe", "フォ fo", "ヴァ va", "ヴィ vi", "ヴェ ve", "ヴォ vo",
            "ティ ti", "ディ di", "トゥ tu", "ドゥ du", "ウィ wi", "ウェ we", "ウォ wo", "ツァ tsa", "ツェ tse", "ツォ tso",
            "イェ ye", "クァ kwa", "グァ gwa", "デュ dyu", "テュ tyu", "フュ fyu"
        };

        foreach (var row in rows)
        {
            var parts = row.Split(' ');
            Add(parts[0], parts[1]);
        }

        // Iteration marks are rare in lyrics; read them as nothing rather than garbage.
        Add("ヽ", string.Empty);
        Add("ヾ", string.Empty);
        return table;
    }
}
