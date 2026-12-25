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
        // Not "ben" nor "er": Ben is a colleague, and ER a place.
        "euh", "heu", "hum", "hmm", "bah", "hein", "uh", "uhh", "um", "umm", "erm",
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

    /// <summary>Words written differently for the same thing.</summary>
    private static readonly Dictionary<string, string> Same = Pairs(
        "euro=euros dollar=dollars heure=heures minus=moins mètre=mètres degré=degrés kilo=kilos litre=litres");

    /// <summary>Said between a number and its decimals: "deux mètres vingt", "trois euros cinquante".</summary>
    private static readonly HashSet<string> Units = new(StringComparer.Ordinal)
    {
        "mètres", "m", "euros", "dollars", "degrés", "kilos", "litres",
    };

    /// <summary>Ordinals no suffix rule finds. The others are their number plus "ième" or "th".</summary>
    private static readonly Dictionary<string, int> IrregularOrdinals = Values(
        "premier=1 première=1 first=1 second=2 seconde=2 deuxième=2 third=3 cinquième=5 fifth=5 eighth=8 "
        + "neuvième=9 ninth=9 twelfth=12 twentieth=20 thirtieth=30");

    /// <summary>Never the end of a longer number: "vingt seconde", "the twenty second timeout".</summary>
    private static readonly HashSet<string> LoneOrdinals = new(StringComparer.Ordinal)
    {
        "premier", "première", "second", "seconde", "deuxième",
    };

    private static Dictionary<string, string> Pairs(string list) =>
        list.Split(' ').Select(pair => pair.Split('=')).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);

    private static Dictionary<string, int> Values(string list) => Pairs(list)
        .ToDictionary(p => p.Key, p => int.Parse(p.Value, CultureInfo.InvariantCulture), StringComparer.Ordinal);

    private static readonly (Regex Find, string Write)[] Rewrites =
    [
        (new(@"^[ \t]*(\d+[.)]|[-*•])[ \t]+", Options | RegexOptions.Multiline, MatchTimeout), ""),
        (new(@"(?<=\d ?h ?|\d:)00(?!\d)", Options, MatchTimeout), ""),
        (new(@"(?<![\p{L}])can['’]?t(?![\p{L}])|(?<![\p{L}])cannot(?![\p{L}])", Options, MatchTimeout), "can not"),
        (new(@"(?<![\p{L}])won['’]t(?![\p{L}])", Options, MatchTimeout), "will not"),
        (new(@"n['’]t(?![\p{L}])", Options, MatchTimeout), " not"),
        (new(@"(?<!après[ \-]|[\p{L}])midi(?![\p{L}])", Options, MatchTimeout), "12 heures"),
        (new(@"(?<![\p{L}])minuit(?![\p{L}])", Options, MatchTimeout), "0 heures"),
        (new(@"(?<=heures? )et demie?(?![\p{L}])|(?<![\p{L}])half past(?![\p{L}])", Options, MatchTimeout), "30"),
        (new(@"(?<=heures? )et quart(?![\p{L}])|(?<![\p{L}])quarter past(?![\p{L}])", Options, MatchTimeout), "15"),
        (new(@"(?<=heures? )moins le quart(?![\p{L}])", Options, MatchTimeout), "moins 15"),
        (new(@"(?<![\p{L}\p{N}])-(?=\d)", Options, MatchTimeout), " moins "),
        (new(@"(?<=\d) [-−] (?=\d+ ?(=|égale))", Options, MatchTimeout), " moins "),
        (new(@"(?<=\d)[ .,\u00A0\u202F](?=\d{3}(?!\d))", Options, MatchTimeout), ""),
        (new(@"(?<=\d)(ère|ème|eme|er|re|nde|nd|st|rd|th|e)(?![\p{L}\p{N}])", Options, MatchTimeout), ""),
        (new(@"(?<=\d)[ \u00A0\u202F]?h(?![\p{L}])", Options, MatchTimeout), " heures "),
        (new(@"%|(?<![\p{L}\p{N}])(pour[ \-]cent|per[ ]?cent)(?![\p{L}\p{N}])", Options, MatchTimeout), " pourcent "),
        (new("€", Options, MatchTimeout), " euros "),
        (new(@"\$", Options, MatchTimeout), " dollars "),
    ];

    private static readonly Regex WordOrNumber = new(@"\p{L}+|\d+(?:[.,]\d+)?", Options, MatchTimeout);

    /// <summary>
    /// Anything that can announce a change of mind. Broad on purpose: it only opens the
    /// removal-only check of <see cref="IsChangeOfMind"/>, which cannot let an invented word in.
    /// </summary>
    private static readonly string[][] Markers =
    [
        .. "non,plutôt,plutot,pardon,enfin,en fait,je veux dire,attends,correction,no,actually,sorry,wait,rather,i mean,scratch that,never mind,make it"
            .Split(',').Select(m => m.Split(' ')),
    ];

    /// <summary>Words that say no. One more or one less says the opposite. "plus" counts after "ne".</summary>
    private static readonly HashSet<string> Negations = new(StringComparer.Ordinal)
    {
        "non", "pas", "jamais", "rien", "aucun", "aucune", "sans", "ni",
        "no", "not", "never", "nothing", "nobody", "none", "without",
    };

    /// <summary>Words that turn a question into its answer, or a number round, when they were not said.</summary>
    private static readonly HashSet<string> Decisive = new(StringComparer.Ordinal)
    {
        "oui", "yes", "je", "tu", "nous", "vous", "i", "you", "we", "moins",
    };

    /// <summary>
    /// The change of mind said outright. Narrow, unlike <see cref="Markers"/>: this one costs a model
    /// call, and "non" or "actually" alone usually corrects nothing.
    /// </summary>
    private static readonly Regex SaidOutright = new(
        @"(?<![\p{L}\p{N}])(non,?[ ](plut[oô]t|pardon|attends|en fait)|(enfin|en fait|ah),?[ ]non|ou plut[oô]t|"
        + @"je veux dire|no,?[ ](wait|actually|sorry|make)|i mean(?=,?[ ])|scratch that|never mind)(?![\p{L}\p{N}])"
        + @"|(?<!non|no),[ ](non|no|actually|pardon|sorry),[ ]",
        Options, MatchTimeout);

    /// <summary>Said before the word that takes something back: "ah mais non", "oh well, no".</summary>
    private static readonly HashSet<string> Openers = new(StringComparer.Ordinal)
    {
        "ah", "oh", "et", "mais", "donc", "alors", "ou", "oui", "ben", "bon", "ok", "okay", "puis", "du", "coup",
        "finalement", "voilà", "and", "but", "so", "or", "well", "yes",
    };

    /// <summary>
    /// Whether <paramref name="repaired"/> lost a "non, plutôt" that took back words said before this
    /// phrase: "non, plutôt lundi" cleaned to "lundi". Those words are already typed, so the reader
    /// would no longer see that they were taken back.
    /// </summary>
    /// <remarks>
    /// Judged on the repair and not on how the phrase starts, because no list holds every way to start.
    /// The correction belongs to the phrase only when words of this phrase were dropped before the marker.
    /// </remarks>
    public static bool HidesACorrection(string phrase, string repaired)
    {
        var said = Read(phrase).Select(t => t.Text).ToArray();
        var kept = Read(repaired).Select(t => t.Text).ToArray();
        if (!Markers.Any(marker => Count(said, marker) > Count(kept, marker))) return false;

        var same = said.Zip(kept).TakeWhile(pair => pair.First == pair.Second).Count();
        var dropped = said.Skip(same).SkipWhile(Openers.Contains).ToArray();
        return same < 2 || Markers.Any(marker => dropped.Take(marker.Length).SequenceEqual(marker));

        static int Count(string[] words, string[] marker) =>
            words.Where((_, i) => words.Skip(i).Take(marker.Length).SequenceEqual(marker)).Count();
    }

    // The shape is asked for at the end, or runs from the first item to the last, so it needs the
    // whole dictation and not one sentence at a time.
    private static readonly Regex Shape = new(
        @"(?<![\p{L}])(listes?|lists?|puces|bullets?|numérotée?s?|numbered|premièrement|deuxièmement|firstly|secondly)(?![\p{L}])",
        Options, MatchTimeout);

    /// <summary>
    /// Whether the layout depends on the whole dictation: a list was asked for or counted out in
    /// <paramref name="heard"/>, or the model made one in <paramref name="clean"/>.
    /// </summary>
    public static bool NeedsWholeLayout(string heard, string clean) => Shape.IsMatch(heard) || ListLine.IsMatch(clean);

    private static readonly Regex ListLine = new(@"^[ \t]*(\d+[.)]|[-*•])[ \t]", Options | RegexOptions.Multiline, MatchTimeout);

    /// <summary>A repeated word, minus the pairs that are ordinary grammar.</summary>
    private static readonly Regex Stutter = new(
        @"(?<![\p{L}\p{N}])(?!nous |vous |très |had |that )(\p{L}{2,}) \1(?![\p{L}\p{N}])", Options, MatchTimeout);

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

    /// <summary>The most words one change of mind may take back.</summary>
    private const int LongestAbandoned = 6;

    /// <summary>One word or number.</summary>
    /// <param name="Text">The word in lower case, or the number in digits.</param>
    /// <param name="IsNumber">False for a lone "un" or an ordinal, which are ordinary words too.</param>
    /// <param name="Spelled">Whether the number was said in words.</param>
    public readonly record struct Token(string Text, bool IsNumber, bool Spelled = false);

    /// <summary>The words of <paramref name="text"/>, without fillers, numbers in digits.</summary>
    public static IReadOnlyList<Token> Read(string text)
    {
        var plain = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        foreach (var (find, write) in Rewrites) plain = find.Replace(plain, write);

        var words = WordOrNumber.Matches(plain).Select(m => m.Value).Where(w => !Fillers.Contains(w)).ToArray();
        for (var i = 0; i + 1 < words.Length; i++)
        {
            // "t'as vu" is "tu as vu". Not "je t'avais prévenu", where it is the one spoken to.
            var before = i > 0 && words[i - 1] is "ne" or "n" ? i - 2 : i - 1;
            if (words[i] == "t" && words[i + 1] is "as" or "es" or "avais" or "étais" or "auras" or "aurais"
                && !(before >= 0 && words[before] is "je" or "j" or "qui")) words[i] = "tu";
        }

        var tokens = new List<Token>(words.Length);
        for (var i = 0; i < words.Length;)
        {
            var word = words[i];
            if (char.IsAsciiDigit(word[0]))
            {
                i++;
                var digits = word.Replace(',', '.');
                if (decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                {
                    // Version 1.10 is not version 1.1, so a decimal keeps its digits as written.
                    var scaled = Scaled(value, words, ref i);
                    if (scaled != value || !digits.Contains('.')) digits = Write(scaled);
                }

                tokens.Add(new Token(digits, IsNumber: true));
            }
            else if (Small.ContainsKey(word) || Scales.ContainsKey(word))
            {
                var start = i;
                var number = WithDecimals(ReadNumber(words, ref i), words, ref i);
                var value = Scaled(number, words, ref i);

                // "un point dix" is 1.10: a decimal carries the digits it was read from.
                var exact = value == number && value != decimal.Truncate(value);
                tokens.Add(new Token(exact ? value.ToString(CultureInfo.InvariantCulture) : Write(value), IsNumber: value != 1 || i - start > 1, Spelled: true));
            }
            else
            {
                tokens.Add(new Token(
                    Ordinal(word) is { } rank ? Write(rank) : Same.GetValueOrDefault(word, word), IsNumber: false));
                i++;
            }
        }

        return Merged(tokens);
    }

    /// <summary>
    /// What may follow a number said in pieces: "trois euros cinquante le kilo". Any other word may be
    /// what its last piece counts: "cinq euros, vingt personnes sont venues", "vingt de ces clients".
    /// </summary>
    private static readonly HashSet<string> AfterNumber = new(StringComparer.Ordinal)
    {
        "le", "la", "les", "l", "à", "au", "aux", "par", "pour", "sur", "sous", "dans", "en", "avec", "sans", "ou", "mais",
        "donc", "ce", "cette", "c", "hier", "demain", "aujourd", "chacun", "chacune", "pièce", "environ", "est", "s", "plus",
        "pile", "précises", "a", "an", "each", "per", "for", "on", "in", "but", "this", "is",
    };

    /// <summary>Whether the number that ends just before token <paramref name="i"/> counts nothing.</summary>
    private static bool EndsANumber(IReadOnlyList<Token> tokens, int i) => i >= tokens.Count || AfterNumber.Contains(tokens[i].Text);

    /// <summary>
    /// Puts together what is said in pieces: "trois mètres virgule cinq" is 3.5 metres, and "huit
    /// heures moins dix" is 7 hours 50. The written forms read the same, so both sides agree.
    /// </summary>
    private static List<Token> Merged(List<Token> tokens)
    {
        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            if (!int.TryParse(tokens[i].Text, NumberStyles.None, CultureInfo.InvariantCulture, out var whole)) continue;

            var unit = tokens[i + 1].Text;
            var link = tokens[i + 2].Text;
            var last = i + 3 < tokens.Count ? tokens[i + 3].Text : "";
            if (Units.Contains(unit))
            {
                var spelledOut = link is "virgule" or "point" or "comma";
                var decimals = spelledOut ? last : link;

                // "cinq euros deux" is not a price, but "trente-sept degrés deux" is a temperature.
                if (decimals.Length == 0 || !decimals.All(char.IsAsciiDigit) || decimals == "0") continue;
                if (!spelledOut && (decimals.Length > 2 || (decimals.Length == 1 && unit != "degrés"))) continue;
                if (!EndsANumber(tokens, spelledOut ? i + 4 : i + 3)) continue;

                tokens[i] = new Token($"{tokens[i].Text}.{decimals}", IsNumber: true, tokens[i].Spelled);
                tokens.RemoveRange(i + 2, spelledOut ? 2 : 1);
            }
            else if (unit == "heures" && link == "moins" && whole is 0 or > 1 and <= 24
                && int.TryParse(last, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes is > 0 and < 60
                && (EndsANumber(tokens, i + 4) || tokens[i + 4].Text == "du"))
            {
                // Not "une heure": it may be 0h50 or 12h50.
                tokens[i] = new Token(Write((whole + 23) % 24), IsNumber: true, tokens[i].Spelled);
                tokens[i + 2] = new Token(Write(60 - minutes), IsNumber: true, tokens[i + 3].Spelled);
                tokens.RemoveAt(i + 3);
            }
        }

        return tokens;
    }

    private static string Write(decimal value) => value.ToString("0.############", CultureInfo.InvariantCulture);

    /// <summary>"2 millions", "3,5 millions": a scale after a finished number multiplies it.</summary>
    private static decimal Scaled(decimal value, string[] words, ref int i) =>
        i < words.Length && value < 1_000 && Scales.TryGetValue(words[i], out var scale) && scale > 100 && i++ >= 0
            ? value * scale
            : value;

    /// <summary>"trois virgule cinq", "three point five".</summary>
    private static decimal WithDecimals(long whole, string[] words, ref int i)
    {
        if (i + 1 >= words.Length || words[i] is not ("virgule" or "point" or "comma") || !Small.ContainsKey(words[i + 1]))
            return whole;

        i++;
        var zeros = "";
        while (i + 1 < words.Length && Small.GetValueOrDefault(words[i], -1) == 0 && Small.ContainsKey(words[i + 1]))
        {
            zeros += "0";
            i++;
        }

        return decimal.Parse($"{whole}.{zeros}{ReadNumber(words, ref i, scales: false)}", CultureInfo.InvariantCulture);
    }

    private static int? Ordinal(string word)
    {
        if (IrregularOrdinals.TryGetValue(word, out var rank)) return rank;
        var stem = word.EndsWith("ième", StringComparison.Ordinal) ? word[..^4]
            : word.EndsWith("th", StringComparison.Ordinal) ? word[..^2]
            : null;
        return stem is null ? null
            : Small.TryGetValue(stem, out rank) || Small.TryGetValue(stem + "e", out rank) ? rank
            : null;
    }

    /// <summary>Reads one number from <paramref name="i"/> on, and stops where the next one starts.</summary>
    private static long ReadNumber(string[] words, ref int i, bool scales = true)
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
            else if (!first && !LoneOrdinals.Contains(words[at]) && Ordinal(words[at]) is { } rank && Follows(group, total, rank))
            {
                // "vingt et unième", "twenty first": an ordinal always ends the number.
                i = at + 1;
                return total + group + rank;
            }
            else if (scales && at == i && Scales.TryGetValue(words[at], out var scale))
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
    /// Every number in <paramref name="tokens"/>, plus each year said in two halves: "vingt
    /// vingt-six" is also 2026.
    /// </summary>
    private static HashSet<string> Numbers(IReadOnlyList<Token> tokens)
    {
        var numbers = tokens.Where(t => char.IsAsciiDigit(t.Text[0])).Select(t => t.Text).ToHashSet(StringComparer.Ordinal);
        for (var i = 1; i < tokens.Count; i++)
        {
            if (Year(tokens, i) is { } year) numbers.Add(year);
            if (Version(tokens, i) is { } version) numbers.Add(version);
        }

        return numbers;
    }

    /// <summary>The year whose second half is token <paramref name="i"/>, or null.</summary>
    private static string? Year(IReadOnlyList<Token> tokens, int i) =>
        i > 0 && i < tokens.Count
        && tokens[i - 1] is { Spelled: true, Text.Length: 2 } century && tokens[i] is { Spelled: true, Text.Length: 2 } rest
            ? century.Text + rest.Text
            : null;

    /// <summary>
    /// "version deux un" for 2.1: the second number is at <paramref name="i"/>. Null without the word,
    /// because "deux trois jours" is not 2.3 days.
    /// </summary>
    private static string? Version(IReadOnlyList<Token> tokens, int i) =>
        i > 1 && i < tokens.Count && tokens[i - 2].Text is "version" or "v" && tokens[i - 1].Text.All(char.IsAsciiDigit) && tokens[i].Text.All(char.IsAsciiDigit)
        && (EndsANumber(tokens, i + 1) || tokens[i + 1].IsNumber)
            ? tokens[i - 1].Text + "." + tokens[i].Text
            : null;

    /// <summary>Whether a "moins" in front of a number is gone: 5 degrees are not -5.</summary>
    private static bool DropsMinus(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired)
    {
        static int Count(IReadOnlyList<Token> tokens) =>
            tokens.Skip(1).Where((t, i) => char.IsAsciiDigit(t.Text[0]) && tokens[i].Text == "moins").Count();

        return Count(repaired) < Count(spoken);
    }

    /// <summary>Whether <paramref name="repaired"/> holds a number that was not said.</summary>
    public static bool AddsNumber(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired)
    {
        var said = Numbers(spoken);
        return repaired.Any(t => t.IsNumber && !said.Contains(t.Text) && !spoken.Any(s => IsPadded(s, t.Text)));
    }

    /// <summary>"trois point zéro" written 3.0, "three point five" written 3.50: only zeros were added.</summary>
    private static bool IsPadded(Token said, string written) =>
        said.Spelled && written.Contains('.') && written.StartsWith(said.Text, StringComparison.Ordinal)
        && written[said.Text.Length..] is var rest && rest.Trim('0') is "" or "."
        && (rest[0] == '.' || said.Text.Contains('.'));

    /// <summary>
    /// Whether a number of <paramref name="spoken"/> is gone. One that became the numbering of a
    /// list is not, nor is the zero of "zéro six", which is written 06.
    /// </summary>
    public static bool DropsNumber(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired, string repairedText)
    {
        if (DropsMinus(spoken, repaired)) return true;

        var written = Numbers(repaired);
        var items = ListItem.Matches(repairedText).Select(m => (m.Groups[1].Value, m.Groups[2].Value.ToLowerInvariant())).ToHashSet();

        for (var i = 0; i < spoken.Count; i++)
        {
            if (!spoken[i].IsNumber || written.Contains(spoken[i].Text)) continue;
            if (i + 1 < spoken.Count && items.Contains((spoken[i].Text, spoken[i + 1].Text))) continue;
            if (spoken[i].Text == "0" && i + 1 < spoken.Count && spoken[i + 1].IsNumber) continue;
            if (repaired.Any(t => IsPadded(spoken[i], t.Text))) continue;
            if (Year(spoken, i) is { } ends && written.Contains(ends)) continue;
            if (Year(spoken, i + 1) is { } starts && written.Contains(starts)) continue;
            if (Version(spoken, i) is { } minor && written.Contains(minor)) continue;
            if (Version(spoken, i + 1) is { } major && written.Contains(major)) continue;
            return true;
        }

        return false;
    }

    /// <summary>A list item's number and its first word, which followed the number when it was said.</summary>
    private static readonly Regex ListItem = new(@"^[ \t]*(\d+)[.)][ \t]+(\p{L}+)", Options | RegexOptions.Multiline, MatchTimeout);

    /// <summary>Whether <paramref name="repaired"/> says yes, I or you where <paramref name="spoken"/> did not.</summary>
    public static bool AddsStance(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired) =>
        repaired.Any(t => Decisive.Contains(t.Text) && !spoken.Any(s => s.Text == t.Text));

    /// <summary>Whether the two do not say no the same number of times.</summary>
    public static bool ChangesNegation(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired) =>
        Refusals(spoken) != Refusals(repaired) || BareNo(repaired) > BareNo(spoken);

    /// <summary>How many "non" have no "pas" after them. "et non pas besoin" must not become "et non, besoin".</summary>
    private static int BareNo(IReadOnlyList<Token> tokens) =>
        tokens.Where((t, i) => t.Text == "non" && !(i + 1 < tokens.Count && tokens[i + 1].Text == "pas")).Count();

    private static int Refusals(IReadOnlyList<Token> said)
    {
        var tokens = WithoutRepeats(said);
        var count = 0;
        for (var i = 0; i < tokens.Count; i++)
        {
            var word = tokens[i].Text;

            // "et non pas lui" says no once. Only after "et": "non, pas grave" says it twice.
            if (word == "non" && i > 0 && tokens[i - 1].Text == "et" && i + 1 < tokens.Count && tokens[i + 1].Text == "pas") continue;

            var no = Negations.Contains(word)
                || (word is "plus" or "personne" && Enumerable.Range(1, 3).Any(back => i >= back && tokens[i - back].Text is "ne" or "n"))
                // As the subject it comes first: "personne n'a", "personne d'autre ne".
                || (word == "personne" && Enumerable.Range(1, 3).Any(on => i + on < tokens.Count && tokens[i + on].Text is "ne" or "n"));
            if (no) count++;
        }

        return count;
    }

    /// <summary>"c'est pas c'est pas grave" says no once: drops up to four words said twice in a row.</summary>
    private static List<Token> WithoutRepeats(IReadOnlyList<Token> tokens)
    {
        var kept = new List<Token>(tokens.Count);
        foreach (var token in tokens)
        {
            kept.Add(token);
            for (var size = 1; size <= 4 && size * 2 <= kept.Count; size++)
            {
                var start = kept.Count - size;
                if (!Enumerable.Range(start, size).All(k => kept[k].Text == kept[k - size].Text)) continue;
                kept.RemoveRange(start, size);
                break;
            }
        }

        return kept;
    }

    /// <summary>
    /// Whether <paramref name="repaired"/> is <paramref name="spoken"/> with abandoned versions
    /// taken out, and nothing else: same words, same order, same last word.
    /// </summary>
    public static bool IsChangeOfMind(IReadOnlyList<Token> spoken, IReadOnlyList<Token> repaired)
    {
        if (spoken.Count == 0 || repaired.Count == 0 || spoken[^1].Text != repaired[^1].Text) return false;

        var kept = repaired.Select(t => t.Text).ToHashSet(StringComparer.Ordinal);
        var next = 0;
        var from = 0;
        var changed = false;
        for (var i = 0; i < spoken.Count; i++)
        {
            if (next == repaired.Count || spoken[i].Text != repaired[next].Text) continue;
            if (i > from)
            {
                if (!IsAbandoned(spoken, from, i, kept)) return false;
                changed = true;
            }

            next++;
            from = i + 1;
        }

        return changed && next == repaired.Count && (from == spoken.Count || IsAbandoned(spoken, from, spoken.Count, kept));
    }

    /// <summary>
    /// Whether the words from <paramref name="from"/> to <paramref name="to"/> are a version taken
    /// back: a few words, a marker, then at most a restart in words that stay ("non mets-le à…").
    /// </summary>
    private static bool IsAbandoned(IReadOnlyList<Token> spoken, int from, int to, HashSet<string> kept)
    {
        int? firstMarker = null;
        var afterMarker = from;
        var abandoned = 0;
        var pending = 0;
        var onlyNo = true;
        for (var i = from; i < to;)
        {
            var marker = Markers.FirstOrDefault(m => i + m.Length <= to
                && m.Select((word, k) => spoken[i + k].Text == word).All(same => same));

            // "du thé et non du café", "time but no money" correct nothing.
            if (marker is ["non"] or ["no"] && i > 0 && spoken[i - 1].Text is "et" or "mais" or "and" or "but") marker = null;
            if (marker is null)
            {
                pending++;
                i++;
                continue;
            }

            firstMarker ??= i;
            abandoned += pending;
            pending = 0;
            onlyNo &= marker is ["non"] or ["no"];
            i += marker.Length;
            afterMarker = i;
        }

        if (firstMarker is not { } first || abandoned > LongestAbandoned) return false;

        // A "non" with nothing before it to take back is an answer, not a correction.
        if (first == from && onlyNo) return false;

        for (var i = afterMarker; i < to; i++)
        {
            if (!kept.Contains(spoken[i].Text) || Negations.Contains(spoken[i].Text)) return false;
        }

        return true;
    }
}
