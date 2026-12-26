namespace VoxScribe.Core;

/// <summary>Turns a hand-made fix of a dictation into the dictionary rules it implies.</summary>
public static class CorrectionProposals
{
    /// <summary>Longer replaced runs are a rewrite, not a misheard phrase.</summary>
    public const int MaxWords = 4;

    private const long MaxTable = 1_000_000;

    private static readonly char[] WordSeparators = [' ', '\t', '\n', '\r'];
    private static readonly char[] EdgePunctuation = ['.', ',', ';', ':', '!', '?', '(', ')', '"', '«', '»', '“', '”', '-', '*', '…'];

    // Not '.' or '-': ".NET" and "--force" start with theirs.
    private static readonly char[] OpeningPunctuation = ['(', '"', '«', '“', '*', '…'];

    /// <summary>
    /// Each run of words that was replaced by another run. Added or removed words, and changes
    /// of case alone, propose nothing: a rule needs something to hear and something else to write.
    /// </summary>
    public static IReadOnlyList<(string Hear, string Write)> From(string before, string after)
    {
        var a = Tokenize(before);
        var b = Tokenize(after);

        // A fix touches a few words of a long text: the common ends need no table.
        var head = 0;
        while (head < a.Length && head < b.Length && Same(a[head], b[head])) head++;
        a = a[head..];
        b = b[head..];
        while (a.Length > 0 && b.Length > 0 && Same(a[^1], b[^1]))
        {
            a = a[..^1];
            b = b[..^1];
        }

        if ((long)a.Length * b.Length > MaxTable) return [];   // rewritten, not fixed

        // Longest common subsequence, from the end, so the walk below goes forwards.
        var common = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                common[i, j] = Same(a[i], b[j])
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
        }

        var found = new List<(string Hear, string Write)>();
        for (int i = 0, j = 0; i < a.Length || j < b.Length;)
        {
            int fromA = i, fromB = j;
            while (i < a.Length && j < b.Length && !Same(a[i], b[j]) || i < a.Length != j < b.Length)
            {
                if (j == b.Length || (i < a.Length && common[i + 1, j] >= common[i, j + 1])) i++;
                else j++;
            }

            if (i - fromA is > 0 and <= MaxWords && j - fromB is > 0 and <= MaxWords)
            {
                var rule = (string.Join(' ', a[fromA..i]), string.Join(' ', b[fromB..j]));
                if (!found.Contains(rule)) found.Add(rule);
            }

            i++;
            j++;
        }

        return found;
    }

    /// <summary>The words of a text without the punctuation around them. A mark that belongs to the word stays.</summary>
    internal static string[] Tokenize(string text) =>
        [.. text.Split(WordSeparators, StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.TrimEnd(EdgePunctuation).TrimStart(OpeningPunctuation))
            .Where(word => word.Length > 0)];

    private static bool Same(string x, string y) => string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
}
