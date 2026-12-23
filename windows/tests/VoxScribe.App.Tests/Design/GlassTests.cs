using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Shouldly;
using VoxScribe.App.Design;
using VoxScribe.App.Views.Pill;
using Xunit;

namespace VoxScribe.App.Tests.Design;

/// <summary>The one pill that shows what is behind it, so its contrast depends on the desktop.</summary>
public sealed class GlassTests
{
    private const double Aa = 4.5;

    private static double Luminance(Color c)
    {
        static double Channel(byte v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow(((v / 255.0) + 0.055) / 1.055, 2.4);
        return (0.2126 * Channel(c.R)) + (0.7152 * Channel(c.G)) + (0.0722 * Channel(c.B));
    }

    private static double Contrast(Color a, Color b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    private static Color Over(Color top, Color under)
    {
        byte Mix(byte t, byte u) => (byte)Math.Round(((t * top.A) + (u * (255 - top.A))) / 255.0);
        return Color.FromRgb(Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Pill_text_passes_AA_over_a_black_and_a_white_desktop(bool dark)
    {
        try
        {
            Themes.Apply("glass", null, dark);
            Tokens.Colors.PillFill.A.ShouldBeLessThan((byte)255);
            foreach (var desktop in new[] { Colors.Black, Colors.White })
            {
                var glass = Over(Tokens.Colors.PillFill, desktop);

                // The lit rim is left out: it ends inside the padding, before any text.
                Contrast(Tokens.Colors.Ink, glass).ShouldBeGreaterThan(Aa);
                Contrast(Tokens.Colors.InkSecondary, glass).ShouldBeGreaterThan(Aa, $"{Tokens.Colors.InkSecondary} on {glass}");
            }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_pill_is_solid_only_when_transparency_is_not_allowed(bool opaque)
    {
        try
        {
            Themes.Apply("glass", null, true);
            GlassPreference.Opaque = opaque;
            var fill = ((SolidColorBrush)new GlassPill().Background!).Color;
            (fill.A == 255).ShouldBe(opaque);
        }
        finally
        {
            GlassPreference.Opaque = false;
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }
}
