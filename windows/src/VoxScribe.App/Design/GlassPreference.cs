using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;

namespace VoxScribe.App.Design;

/// <summary>Whether see-through surfaces are allowed right now.</summary>
internal static class GlassPreference
{
    /// <summary>True when Windows transparency is off or a high-contrast theme is on.</summary>
    public static bool Opaque { get; set; }

    /// <summary>Asks Windows. Replaced in tests.</summary>
    internal static Func<bool> Read { get; set; } = () =>
        !PlatformFactory.TransparencyEnabled()
            || Application.Current?.PlatformSettings?.GetColorValues().ContrastPreference == ColorContrastPreference.High;

    /// <summary>Reads both switches again.</summary>
    public static void Refresh()
    {
        var before = Opaque;
        Opaque = Read();
        if (Opaque != before) Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Raised when <see cref="Refresh"/> found another answer.</summary>
    public static event EventHandler? Changed;

    /// <summary>The colour as given, or solid when glass is not allowed.</summary>
    public static Color Fill(Color glass) => Opaque ? Color.FromRgb(glass.R, glass.G, glass.B) : glass;
}
