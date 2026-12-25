using System.Text;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>
/// Turns what the recogniser heard into text, phrase by phrase. Shared by a live dictation and by
/// a recording transcribed later, so a retry reads exactly as the dictation would have.
/// </summary>
internal static class PhraseText
{
    /// <summary>One phrase after the dictionary and, when asked for, spoken punctuation.</summary>
    public static (string Text, IReadOnlyList<AppliedCorrection> Applied) Correct(
        DictionaryCorrector corrector, string heard, bool spokenPunctuation)
    {
        var (corrected, applied) = corrector.Apply(heard);
        return (spokenPunctuation ? VoiceCommandProcessor.Apply(corrected) : corrected, applied);
    }

    /// <summary>
    /// What goes between the text so far and the next phrase: nothing at the start or after
    /// a spoken newline, otherwise one space.
    /// </summary>
    public static string Separator(ReadOnlySpan<char> soFar) =>
        soFar.Length == 0 || soFar[^1] == '\n' ? string.Empty : " ";

    /// <summary>The phrases as one text.</summary>
    public static string Join(IEnumerable<string> phrases)
    {
        var text = new StringBuilder();
        var last = string.Empty;
        foreach (var phrase in phrases)
        {
            text.Append(Separator(last)).Append(phrase);
            if (phrase.Length > 0) last = phrase;
        }

        return text.ToString();
    }
}
