namespace VoxScribe.Core;

/// <summary>How cleaned text should read in the windows whose title contains a word.</summary>
/// <param name="TitleContains">Part of a window title, any case.</param>
/// <param name="Tone">The instruction, in the user's words.</param>
public sealed record AppTone(string TitleContains, string Tone);

/// <summary>Picks the tone for a window.</summary>
public static class AppTones
{
    /// <summary>The first matching rule's tone, or null. The title is only compared here, never sent.</summary>
    public static string? For(IReadOnlyList<AppTone>? tones, string? windowTitle) =>
        string.IsNullOrEmpty(windowTitle)
            ? null
            : tones?.FirstOrDefault(t => t.TitleContains.Length > 0 && t.Tone.Length > 0
                && windowTitle.Contains(t.TitleContains, StringComparison.OrdinalIgnoreCase))?.Tone;
}
