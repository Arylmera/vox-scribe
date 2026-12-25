namespace VoxScribe.Core;

/// <summary>Makes a dictation continue the text already in front of the caret.</summary>
public static class TextJoin
{
    /// <summary>Marks a space belongs after. Anything else — an apostrophe, a slash, an opening bracket — gets none.</summary>
    private const string Closing = ".,;:!?…)]}»”%";

    /// <summary>
    /// Words the recogniser capitalises only because its segment starts there. A closed list, so a
    /// name keeps its capital; "I" is left out for the same reason.
    /// </summary>
    private static readonly HashSet<string> Common = new(StringComparer.Ordinal)
    {
        "Le", "La", "Les", "Un", "Une", "Des", "Du", "De", "Et", "Ou", "Mais", "Donc", "Car", "Que", "Qui",
        "Quand", "Si", "Je", "Tu", "Il", "Elle", "On", "Nous", "Vous", "Ils", "Elles", "Ce", "Ça", "Cette",
        "Pour", "Par", "Avec", "Sans", "Dans", "Sur", "Alors", "Puis", "Parce",
        "The", "A", "An", "And", "Or", "But", "So", "Because", "That", "Which", "When", "If", "You", "He",
        "She", "It", "We", "They", "This", "These", "For", "With", "In", "On", "To", "Of", "Then",
    };

    /// <summary>
    /// <paramref name="text"/> as it should be typed after <paramref name="before"/>: a leading
    /// space where one belongs, and no capital on a common word in mid-sentence.
    /// </summary>
    /// <param name="before">The text in front of the caret; null when unknown.</param>
    /// <param name="text">The dictation.</param>
    /// <param name="verbatim">Leaves the capitals alone.</param>
    public static string After(string? before, string text, bool verbatim = false)
    {
        if (string.IsNullOrEmpty(before) || text.Length == 0 || !char.IsLetterOrDigit(text[0])) return text;

        var tail = before.TrimEnd(' ', '\u00A0');
        if (!verbatim && tail.Length > 0 && (char.IsLetterOrDigit(tail[^1]) || tail[^1] is ',' or ';'))
        {
            var end = 0;
            while (end < text.Length && char.IsLetter(text[end])) end++;
            if (Common.Contains(text[..end])) text = char.ToLowerInvariant(text[0]) + text[1..];
        }

        var last = before[^1];
        return char.IsLetterOrDigit(last) || Closing.Contains(last, StringComparison.Ordinal) ? " " + text : text;
    }
}
