using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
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
    public void Text_on_the_floating_glass_passes_AA_with_and_without_the_light_behind_it(bool dark)
    {
        try
        {
            foreach (var variant in Themes.Find("glass").Variants)
            {
                Themes.Apply("glass", variant.Id, dark);
                foreach (var ground in new[] { Tokens.Colors.Chassis, Over(GlassMaterial.Glow, Tokens.Colors.Chassis) })
                {
                    var body = Over(GlassMaterial.Body, ground);
                    var lens = Over(GlassMaterial.Lens, body);
                    Contrast(Tokens.Colors.InkSecondary, ground).ShouldBeGreaterThan(Aa, $"{variant.Id} ground");
                    Contrast(Tokens.Colors.InkSecondary, body).ShouldBeGreaterThan(Aa, $"{variant.Id} body");
                    Contrast(Tokens.Colors.Accent, lens).ShouldBeGreaterThan(Aa, $"{variant.Id} lens");
                }
            }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaTheory]
    [InlineData("glass", false, true)]
    [InlineData("glass", true, false)]
    [InlineData("tide", false, false)]
    public void The_first_window_has_a_see_through_sidebar_only_in_Glass_and_only_when_Windows_allows_it(
        string theme, bool opaque, bool seeThrough)
    {
        var read = GlassPreference.Read;
        try
        {
            Themes.Apply(theme, null, true);
            GlassPreference.Opaque = false;
            GlassPreference.Read = () => opaque;
            var window = new MainWindow { ExitAllowed = true };
            window.Show();
            var nav = window.GetVisualDescendants().OfType<Border>().First(b => b.Width == Themes.Active.NavWidth);
            (((SolidColorBrush)nav.Background!).Color.A < 255).ShouldBe(seeThrough);
            window.Close();
        }
        finally
        {
            GlassPreference.Read = read;
            GlassPreference.Opaque = false;
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void An_open_window_turns_solid_as_a_whole_when_the_Windows_switch_changes()
    {
        var read = GlassPreference.Read;
        try
        {
            Themes.Apply("glass", null, true);
            GlassPreference.Read = () => false;
            var window = new MainWindow { ExitAllowed = true };
            window.Show();
            byte Nav() => ((SolidColorBrush)window.GetVisualDescendants().OfType<Border>()
                .First(b => b.Width == Themes.Active.NavWidth).Background!).Color.A;
            Nav().ShouldBeLessThan((byte)255);

            GlassPreference.Read = () => true;
            GlassPreference.Refresh();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Nav().ShouldBe((byte)255);
            window.Close();
        }
        finally
        {
            GlassPreference.Read = read;
            GlassPreference.Opaque = false;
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
