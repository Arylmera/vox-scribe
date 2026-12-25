using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VoxScribe.App.Design;

/// <summary>
/// The Glass theme's one material: a clear body, a rim lit at the top and the bottom, a darkened
/// edge outside it. Worn by what floats (the navigation, the settings tabs, the pill), never by
/// the content under it.
/// </summary>
internal static class GlassMaterial
{
    private const byte RimBright = 0xE6;
    private const byte RimFaint = 0x1C;
    private const byte RimReturn = 0x99;
    private const double RimFaintFrom = 0.35;
    private const double RimFaintTo = 0.7;
    private const uint EdgeLight = 0x2E0C1830;
    private const uint EdgeDark = 0x99000000;
    private const uint DropShadow = 0x2E000814;
    private const double DropY = 8;
    private const double DropBlur = 24;
    private const uint InnerGlow = 0x40FFFFFF;
    private const double InnerY = 1;
    private const double InnerBlur = 2;
    private const double BodyOpacity = 0.6;
    private const double LensOpacity = 0.7;
    private const byte GlowAlphaLight = 0x30;
    private const byte GlowAlphaDark = 0x38;
    private const double GlowCentreX = 0.1;
    private const double GlowCentreY = 0.12;
    private const double GlowRadius = 0.75;

    /// <summary>Whether the active theme wears glass and Windows allows it.</summary>
    public static bool Active => Themes.Active.Translucent && !GlassPreference.Opaque;

    /// <summary>The see-through body of a floating control.</summary>
    public static Color Body => At(Tokens.Colors.Panel, BodyOpacity);

    /// <summary>The body of the selected item, a clearer lens set into the glass around it.</summary>
    public static Color Lens => At(Tokens.Colors.Cap, LensOpacity);

    /// <summary>The accent light the glass has behind it, at its strongest.</summary>
    public static Color Glow => Color.FromArgb(
        Themes.IsDark ? GlowAlphaDark : GlowAlphaLight, Tokens.Colors.Accent.R, Tokens.Colors.Accent.G, Tokens.Colors.Accent.B);

    /// <summary>Dresses <paramref name="border"/> in <paramref name="body"/>; solid, with a plain edge, when glass is not allowed.</summary>
    public static void Dress(Border border, Color body)
    {
        border.Background = new SolidColorBrush(GlassPreference.Fill(body));
        border.BorderThickness = new Thickness(Tokens.Border.Hairline);
        border.BorderBrush = GlassPreference.Opaque ? Tokens.Brushes.InkSecondary : Rim();
        border.BoxShadow = new BoxShadows(
            new BoxShadow { Spread = Tokens.Border.Hairline, Color = Color.FromUInt32(Themes.IsDark ? EdgeDark : EdgeLight) },
            [
                new BoxShadow { OffsetY = DropY, Blur = DropBlur, Color = Color.FromUInt32(DropShadow) },
                new BoxShadow { IsInset = true, OffsetY = InnerY, Blur = InnerBlur, Color = Color.FromUInt32(InnerGlow) },
            ]);
    }

    /// <summary>Bright along the top, faint down the sides, and a little light back at the bottom.</summary>
    public static LinearGradientBrush Rim() => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(White(RimBright), 0),
            new GradientStop(White(RimFaint), RimFaintFrom),
            new GradientStop(White(RimFaint), RimFaintTo),
            new GradientStop(White(RimReturn), 1),
        },
    };

    /// <summary>A soft light in the accent behind the navigation: without it, glass has nothing to show.</summary>
    public static RadialGradientBrush GlowBrush() => new()
    {
        Center = new RelativePoint(GlowCentreX, GlowCentreY, RelativeUnit.Relative),
        GradientOrigin = new RelativePoint(GlowCentreX, GlowCentreY, RelativeUnit.Relative),
        RadiusX = new RelativeScalar(GlowRadius, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(GlowRadius, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(Glow, 0),
            new GradientStop(Color.FromArgb(0, Glow.R, Glow.G, Glow.B), 1),
        },
    };

    private static Color White(byte alpha) => Color.FromArgb(alpha, byte.MaxValue, byte.MaxValue, byte.MaxValue);

    private static Color At(Color colour, double opacity) =>
        Color.FromArgb((byte)(byte.MaxValue * opacity), colour.R, colour.G, colour.B);
}
