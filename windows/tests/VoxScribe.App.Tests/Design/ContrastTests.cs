using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using VoxScribe.Core;
using VoxScribe.Dictionary;

namespace VoxScribe.App.Tests.Design;

/// <summary>
/// WCAG AA for every text/ground pair the views actually draw, across all five themes, both
/// modes and every accent variant. A failure lists every offending pair at once.
/// </summary>
public sealed class ContrastTests
{
    private const double Text = 4.5;
    private const double Large = 3.0;

    [AvaloniaFact]
    public void Every_theme_mode_and_variant_meets_WCAG_AA()
    {
        var failures = new List<string>();
        try
        {
            foreach (var theme in Themes.All)
                foreach (var variant in theme.Variants)
                    foreach (var dark in new[] { false, true })
                    {
                        Themes.Apply(theme.Id, variant.Id, dark);
                        var where = $"{theme.Id}/{variant.Id}/{(dark ? "dark" : "light")}";
                        var c = new
                        {
                            Tokens.Colors.Chassis,
                            Tokens.Colors.Panel,
                            Tokens.Colors.Cap,
                            Tokens.Colors.Hover,
                            Tokens.Colors.Ink,
                            Tokens.Colors.InkSecondary,
                            Tokens.Colors.Accent,
                            Tokens.Colors.AccentFill,
                            Tokens.Colors.OnAccent,
                            Tokens.Colors.AccentTint,
                            Pill = Opaque(Tokens.Colors.PillFill),
                            Tokens.Colors.Positive,
                            Tokens.Colors.Caution,
                        };

                        void Check(string pair, Color fg, Color bg, double min)
                        {
                            var ratio = Tokens.Colors.GetContrastRatio(fg, bg);
                            if (ratio < min) failures.Add($"{where}: {pair} {ratio:F2}:1 < {min}:1");
                        }

                        foreach (var (name, ground) in new[] { ("ground", c.Chassis), ("surface", c.Panel), ("raised", c.Cap), ("hover", c.Hover) })
                        {
                            Check($"ink/{name}", c.Ink, ground, Text);
                            Check($"muted/{name}", c.InkSecondary, ground, Text);
                        }

                        Check("accent/ground", c.Accent, c.Chassis, Text);
                        Check("accent/surface", c.Accent, c.Panel, Text);
                        Check("onAccent/accentFill", c.OnAccent, c.AccentFill, Text);
                        Check("ink/pill", c.Ink, c.Pill, Text);
                        Check("muted/pill", c.InkSecondary, c.Pill, Text);
                        Check("accent/pill", c.Accent, c.Pill, Text);
                        Check("positive/ground", c.Positive, c.Chassis, Text);
                        Check("positive/surface", c.Positive, c.Panel, Text);
                        Check("caution/ground", c.Caution, c.Chassis, Text);
                        Check("caution/surface", c.Caution, c.Panel, Text);
                        Check("record/ground", Tokens.Colors.Record, c.Chassis, Large);

                        if (theme.NavSelection == Selection.Tint)
                        {
                            Check("accent/tint-over-surface", c.Accent, Over(c.AccentTint, c.Panel), Text);
                        }

                        if (theme.HeroStat == HeroStyle.Tint)
                        {
                            Check("accent/tint-over-ground (hero, large)", c.Accent, Over(c.AccentTint, c.Chassis), Large);
                        }
                    }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }

        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    /// <summary>
    /// The colour pairs above say nothing about text a view dims with opacity. This walks the
    /// list views as rendered, so a dimmed label cannot slip past the gate.
    /// </summary>
    [AvaloniaFact]
    public void Every_text_the_list_views_draw_meets_WCAG_AA()
    {
        var failures = new HashSet<string>();
        var folder = Directory.CreateTempSubdirectory("vox-contrast-").FullName;
        var full = new TranscriptStore(Path.Combine(folder, "full.jsonl"));
        full.Add(new TranscriptRecord { Text = "hello", CleanupSeconds = 0.7 });
        var empty = new TranscriptStore(Path.Combine(folder, "empty.jsonl"));
        var words = new DictionaryFile(Path.Combine(folder, "dictionary.txt"));
        words.Add(DictionaryEntry.Correction("get hub", "GitHub"));
        var noWords = new DictionaryFile(Path.Combine(folder, "none.txt"));
        var seen = 0;
        try
        {
            foreach (var theme in Themes.All)
                foreach (var dark in new[] { false, true })
                {
                    Themes.Apply(theme.Id, null, dark);
                    Control[] views =
                    [
                        new TranscriptionsView(full), new TranscriptionsView(empty),
                        new DictionaryView(words, empty), new DictionaryView(noWords, empty),
                    ];
                    foreach (var view in views)
                    {
                        var window = new Window { Width = 800, Height = 600, Content = view };
                        window.Show();
                        foreach (var text in view.GetVisualDescendants().OfType<TextBlock>())
                        {
                            // Watermarks and disabled controls are Fluent's own; WCAG exempts the latter.
                            if (string.IsNullOrWhiteSpace(text.Text ?? text.Inlines?.Text) || !text.IsEffectivelyVisible
                                || !text.IsEffectivelyEnabled || text.TemplatedParent is TextBox) continue;
                            if (text.Foreground is not ISolidColorBrush brush) continue;
                            seen++;
                            var alpha = (byte)Math.Round(brush.Color.A * brush.Opacity);
                            var ink = Color.FromArgb(alpha, brush.Color.R, brush.Color.G, brush.Color.B);
                            var ratio = new[] { Tokens.Colors.Deck, Tokens.Colors.Chassis }
                                .Min(ground => Tokens.Colors.GetContrastRatio(Over(ink, ground), ground));
                            if (ratio < Text) failures.Add($"{theme.Id}/{(dark ? "dark" : "light")} \"{text.Text ?? text.Inlines?.Text}\" {ratio:F2}:1");
                        }

                        window.Close();
                    }
                }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }

        seen.ShouldBeGreaterThan(100);
        failures.ShouldBeEmpty(string.Join(Environment.NewLine, failures));
    }

    private static Color Opaque(Color c) => Color.FromRgb(c.R, c.G, c.B);

    private static Color Over(Color top, Color bottom)
    {
        var a = top.A / 255.0;
        byte Mix(byte t, byte b) => (byte)Math.Round((t * a) + (b * (1 - a)));
        return Color.FromRgb(Mix(top.R, bottom.R), Mix(top.G, bottom.G), Mix(top.B, bottom.B));
    }
}
