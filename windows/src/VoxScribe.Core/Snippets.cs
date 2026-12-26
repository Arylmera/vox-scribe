using System.Text;

namespace VoxScribe.Core;

/// <summary>A phrase that, dictated alone, types a stored block of text.</summary>
/// <param name="Say">What is said.</param>
/// <param name="Type">What is typed instead.</param>
public sealed record Snippet(string Say, string Type);

/// <summary>Finds the snippet a dictation asks for.</summary>
public static class Snippets
{
    /// <summary>
    /// The block for <paramref name="spoken"/>, or null. The whole dictation has to be the
    /// phrase: a snippet's name inside a sentence is just a word in that sentence.
    /// </summary>
    public static string? Expand(IReadOnlyList<Snippet>? snippets, string spoken)
    {
        if (snippets is not { Count: > 0 } || Key(spoken) is not { Length: > 0 } key) return null;
        return snippets.FirstOrDefault(s => s.Type.Length > 0 && Key(s.Say) == key)?.Type;
    }

    /// <summary>
    /// Letters and digits only, lower case, one space between words. Recognisers add a capital
    /// and a full stop, and differ on hyphens and apostrophes.
    /// </summary>
    internal static string Key(string text)
    {
        var key = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormC))
        {
            if (char.IsLetterOrDigit(c)) key.Append(char.ToLowerInvariant(c));
            else if (key.Length > 0 && key[^1] != ' ') key.Append(' ');
        }

        return key.ToString().TrimEnd();
    }
}
