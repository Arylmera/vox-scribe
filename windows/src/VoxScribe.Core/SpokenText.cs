using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VoxScribe.Core;

/// <summary>
/// Reads a dictation as what was meant, so "euh vingt cinq pour cent" and "25 %" compare equal.
/// French and English, deterministic. Used to judge a repair, never to rewrite what is typed.
/// </summary>
public static class SpokenText
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private static readonly HashSet<string> Fillers = new(StringComparer.Ordinal)
    {
        "euh", "heu", "hum", "hmm", "bah", "ben", "hein", "uh", "uhh", "um", "umm", "er", "erm",
    };

    private static readonly Dictionary<string, int> Small = Values(
        "zéro=0 un=1 une=1 deux=2 trois=3 quatre=4 cinq=5 six=6 sept=7 huit=8 neuf=9 dix=10 onze=11 "
        + "douze=12 treize=13 quatorze=14 quinze=15 seize=16 vingt=20 vingts=20 trente=30 quarante=40 "
        + "cinquante=50 soixante=60 septante=70 huitante=80 nonante=90 zero=0 one=1 two=2 three=3 four=4 "
        + "five=5 seven=7 eight=8 nine=9 ten=10 eleven=11 twelve=12 thirteen=13 fourteen=14 fifteen=15 "
        + "sixteen=16 seventeen=17 eighteen=18 nineteen=19 twenty=20 thirty=30 forty=40 fifty=50 sixty=60 "
        + "seventy=70 eighty=80 ninety=90");

    private static readonly Dictionary<string, int> Scales = Values(
        "cent=100 cents=100 hundred=100 mille=1000 thousand=1000 million=1000000 millions=1000000");

    /// <summary>Words written differently for the same thing. An ordinal is its digit, as in "1er".</summary>
    private static readonly Dictionary<string, string> Same = Pairs(
        "euro=euros dollar=dollars heure=heures premier=1 première=1 first=1 deuxième=2 second=2 "
        + "seconde=2 troisième=3 third=3");

    private static Dictionary<string, string> Pairs(string list) =>
        list.Split(' ').Select(pair => pair.Split('=')).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    private static Dictionary<string, int> Values(string list) => Pairs(list)
        .ToDictionary(p => p.Key, p => int.Parse(p.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);

    private static readonly (Regex Find, string Write)[] Rewrites =
    [
        (new(@"^[ \t]*(\d+[.)]|[-*•])[ \t]+", Options | RegexOptions.Multiline, MatchTimeout), ""),
        (new(@"(?<=\d)[ .,\u00A0\u202F](?=\d{3}(?!\d))", Options, MatchTimeout), ""),
        (new(@"(?<=\d)(ère|ème|eme|er|re|nde|nd|st|rd|th|e)(?![\p{L}\p{N}])", Options, MatchTimeout), ""),
        (new(@"(?<=\d)[ \u00A0\u202F]?h(?![\p{L}])", Options, MatchTimeout), " heures "),
        (new(@"%|(?<![\p{L}\p{N}])(pour[ \-]cent|per[ ]?cent)(?![\p{L}\p{N}])", Options, MatchTimeout), " pourcent "),
        (new("€", Options, MatchTimeout), " euros "),
        (new(@"\$", Options, MatchTimeout), " dollars "),
    ];

    private static readonly Regex WordOrNumber = new(@"\p{L}+|\d+", Options, MatchTimeout);

    /// <summary>
    /// Anything that can announce a change of mind. Broad on purpose: it only opens the
    /// removal-only check of <see cref="IsChangeOfMind"/>, which cannot let an invented word in.
    /// </summary>
    private static readonly Regex Marker = new(
        @"(?<![\p{L}\p{N}])(non|plut[oô]t|pardon|enfin|en fait|je veux dire|attends|correction|"
        + @"no|actually|sorry|wait|rather|i mean|scratch that|never mind|make it)(?![\p{L}\p{N}])",
        Options, MatchTimeout);

    /// <summary>Words that say no. Losing one says the opposite.</summary>
    private static readonly HashSet<string> Negations = new(StringComparer.Ordinal) { "pas", "jamais", "not", "never" };

    /// <summary>Words that turn a sentence round, or a question into its answer, when they were not said.</summary>
    private static readonly HashSet<string> Decisive = new(Negations, StringComparer.Ordinal)
    {
        "oui", "non", "yes", "no", "je", "tu", "nous", "vous", "i", "you", "we",
    };

    /// <summary>
    /// The change of mind said outright. Narrow, unlike <see cref="Marker"/>: this one costs a model
    /// call, and "non" or "actually" alone usually corrects nothing.
    /// </summary>
    private static readonly Regex SaidOutright = new(
        @"(?<![\p{L}\p{N}])(non,?[ ](plut[oô]t|pardon|attends|en fait)|(enfin|en fait|ah),?[ ]non|ou plut[oô]t|"
        + @"je veux dire|no,?[ ](wait|actually|sorry|make)|i mean|scratch that|never mind)(?![\p{L}\p{N}])"
        + @"|,[ ](non|no|actually|pardon|sorry),[ ]",
        Options, MatchTimeout);

    /// <summary>"nous nous" and "vous vous" are grammar, not a stutter.</summary>
    private static readonly Regex Stutter = new(
        @"(?<![\p{L}\p{N}])(?!nous |vous )(\p{L}{2,}) \1(?![\p{L}\p{N}])", Options, MatchTimeout);

    private static readonly Regex PercentInWords = new(@"(?<![\p{L}])(pour cent|per ?cent)(?![\p{L}])", Options, MatchTimeout);

    /// <summary>
    /// Whether a raw dictation holds something a cleanup would fix: a filler, a stutter, a change of
    /// mind, or a number spelled out. A fixed rule, so a clean dictation costs nothing.
    /// </summary>
    public static bool NeedsCleanup(string text)
    {
        var plain = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        if (SaidOutright.IsMatch(plain) || Stutter.IsMatch(plain) || PercentInWords.IsMatch(plain)) return true;

        var words = WordOrNumber.Matches(plain).Select(m => m.Value).ToArray();
        if (words.Any(Fillers.Contains)) return true;

        static bool Spelled(string word) => Small.ContainsKey(word) || Scales.ContainsKey(word);
        for (var i = 1; i < words.Length; i++)
        {
            var before = words[i - 1] is "et" or "and" && i > 1 ? words[i - 2] : words[i - 1];
            if (Spelled(words[i]) && Spelled(before)) return true;
        }

        return false;
    }

    /// <summary>The most words one change of mind may remove, its own marker included.</summary>
    private const int MaxRemovedPerMarker = 10;

    /// <summary>One word or number.</summary>
    /// <param name="Text">The word in lower case, or the number in digits.</param>
    /// <param name="IsNumber">False for a lone "un" or an ordinal, which are ordinary words too.</param>
    public readonly record struct Token(string Text, bool IsNumber);

    /// <summary>The words of <paramref name="text"/>, without fillers, numbers in digits.</summary>
    public static IReadOnlyList<Token> Read(string text)
    {
        var plain = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        foreach (var (find, write) in Rewrites) plain = find.Replace(plain, write);

        var words = WordOrNumber.Matches(plain).Select(m => m.Value).Where(w => !Fillers.Contains(w)).ToArray();
        var tokens = new List<Token>(words.Length);
        for (var i = 0; i < words.Length;)
        {
            var word = words[i];
            if (char.IsAsciiDigit(word[0]))
            {
                var digits = word.TrimStart('0');
                tokens.Add(new Token(digits.Length == 0 ? "0" : digits, IsNumber: true));
                i++;
            }
            else if (Small.ContainsKey(word) || Scales.ContainsKey(word))
            {
                var start = i;
                var value = ReadNumber(words, ref i);
                tokens.Add(new Token(value.ToString(CultureInfo.InvariantCulture), IsNumber: value != 1 || i - start > 1));
            }
            else
            {
                tokens.Add(new Token(Same.GetValueOrDefault(word, word), IsNumber: false));
                i++;
            }
        }

        return tokens;
    }

    /// <summary>Reads one number from <paramref name="i"/> on, and stops where the next one starts.</summary>
    private static long ReadNumber(string[] words, ref int i)
    {
        long total = 0;
        var group = 0;
        for (var first = true; i < words.Length; first = false)
        {
            // "vingt et un", "two hundred and fifty": the link belongs to the number only
            // when the number goes on after it.
            var at = !first && words[i] is "et" or "and" && i + 1 < words.Length ? i + 1 : i;

            if (Small.TryGetValue(words[at], out var small))
            {
                if (small == 20 && group % 100 == 4) group += 76;   // quatre-vingt
                else if (first || Follows(group, total, small)) group += small;
                else break;
            }
            else if (at == i && Scales.TryGetValue(words[at], out var scale))
            {
                if (scale == 100 && group < 100) group = Math.Max(group, 1) * 100;
                else if (scale > 100 && (total == 0 || total >= scale * 1_000L))
                {
                    total += Math.Max(group, 1) * (long)scale;
                    group = 0;
                }
                else break;
            }
            else break;

            i = at + 1;
        }

        return total + group;
    }

    private static bool Follows(int group, long total, int next)
    {
        var tens = group % 100;
        if (tens == 0) return next > 0 && (group > 0 || total > 0);
        return next switch
        {
            0 => false,
            < 10 => tens % 10 == 0 && (tens > 10 || next >= 7),   // dix-sept, but not "dix deux"
            < 20 => tens is 60 or 80,                             // soixante-dix, quatre-vingt-onze
            _ => false,
        };
    }

    /// <summary>
    /// Every number in <paramref name="tokens"/>, plus each pair said in a row as one: "vingt
    /// vingt-six" is also 2026.
    /// </summary>
    public static IReadOnlySet<string> Numbers(IReadOnlyList<Token> tokens)
    {
        var numbers = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (!char.IsAsciiDigit(tokens[i].Text[0])) continue;
            numbers.Add(tokens[i].Text);
            if (i > 0 && tokens[i].IsNumber && tokens[i - 1].IsNumber) numbers.Add(tokens[i - 1].Text + tokens[i].Text);
        }

        return numbers;
    }

    /// <summary>Whether something in <paramref name="text"/> can announce a change of mind.</summary>
    public static bool MayChangeMind(string text) => Marker.IsMatch(text);

    /// <summary>Whether <paramref name="repaired"/> says no, yes, I or you where <paramref name="spoken"/> did not.</summary>
    public static bool AddsStance(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired) =>
        repaired.Any(t => Decisive.Contains(t.Text) && !spoken.Contains(t));

    /// <summary>Whether <paramref name="repaired"/> lost a negation of <paramref name="spoken"/>.</summary>
    public static bool DropsNegation(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired) =>
        spoken.Any(t => Negations.Contains(t.Text) && !repaired.Contains(t));

    /// <summary>
    /// Whether <paramref name="repaired"/> is <paramref name="spoken"/> with an abandoned version
    /// taken out: same words, same order, same last word, and not much missing.
    /// </summary>
    public static bool IsChangeOfMind(string spoken, string repaired)
    {
        var markers = Marker.Count(spoken);
        if (markers == 0) return false;

        var said = Read(spoken);
        var kept = Read(repaired);
        if (kept.Count == 0 || said[^1].Text != kept[^1].Text) return false;
        if (said.Count - kept.Count > markers * MaxRemovedPerMarker) return false;

        var next = 0;
        foreach (var token in said)
        {
            if (next < kept.Count && token.Text == kept[next].Text) next++;
        }

        return next == kept.Count;
    }
}
