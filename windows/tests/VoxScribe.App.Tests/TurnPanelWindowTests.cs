using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Design;
using VoxScribe.App.Tests.Design;
using VoxScribe.App.Views;
using VoxScribe.Core;
using Xunit;

namespace VoxScribe.AppTests;

/// <summary>Conversation mode's panel: what it shows, and that it never takes the focus.</summary>
public sealed class TurnPanelWindowTests
{
    private static readonly PanelBlock Code = new("csharp", "var a = 1;");
    private static readonly PanelBlock Shell = new("bash", "ls");

    [AvaloniaFact]
    public void It_shows_each_block_and_never_activates()
    {
        var panel = new TurnPanelWindow();

        panel.Present([Code, Shell]);

        panel.IsVisible.ShouldBeTrue();
        panel.ShowActivated.ShouldBeFalse();
        panel.Focusable.ShouldBeFalse();
        var texts = panel.GetVisualDescendants().OfType<TextBlock>().ToList();
        texts.ShouldContain(t => t.Text == "csharp");
        texts.ShouldContain(t => t.Text == "var a = 1;");
        texts.ShouldContain(t => t.Text == "bash");
        panel.Close();
    }

    [Theory]
    [InlineData("+ added", true)]
    [InlineData("- removed", true)]
    [InlineData("@@ -1,2 +1,2 @@", true)]
    [InlineData("  context", false)]
    [InlineData("+++ b/file.cs", false)]
    [InlineData("--- a/file.cs", false)]
    public void Only_the_changed_lines_of_a_diff_are_coloured(string line, bool coloured)
    {
        (TurnPanelWindow.DiffColour(line, dark: true) is not null).ShouldBe(coloured);
        (TurnPanelWindow.DiffColour(line, dark: false) is not null).ShouldBe(coloured);
    }

    /// <summary>They are drawn on the deck, and red is for the recording dot.</summary>
    [AvaloniaFact]
    public void Diff_colours_read_in_every_theme_and_none_is_red()
    {
        try
        {
            foreach (var theme in Themes.All)
                foreach (var dark in new[] { false, true })
                {
                    Themes.Apply(theme.Id, null, dark);
                    var ground = Tokens.Colors.Deck;
                    ground.A.ShouldBe(byte.MaxValue);
                    foreach (var line in new[] { "+ a", "- a", "@@ a" })
                    {
                        var ink = TurnPanelWindow.DiffColour(line, dark).ShouldNotBeNull();
                        DoctrineTests.IsRed(ink).ShouldBeFalse($"{line} {(dark ? "dark" : "light")}");
                        Tokens.Colors.GetContrastRatio(ink, ground).ShouldBeGreaterThanOrEqualTo(4.5, $"{line} {theme.Id} {(dark ? "dark" : "light")}");
                    }
                }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void A_diff_block_is_coloured_and_any_other_is_plain()
    {
        var panel = new TurnPanelWindow();

        panel.Present([new PanelBlock("diff", "- a\n+ b"), new PanelBlock("csharp", "- a")]);

        var bodies = panel.GetVisualDescendants().OfType<TextBlock>().ToList();
        bodies.Count(t => t.Inlines is { Count: 2 }).ShouldBe(1);
        bodies.ShouldContain(t => t.Text == "- a");
        panel.Close();
    }

    [AvaloniaFact]
    public void The_close_button_hides_the_panel_without_a_click_on_it()
    {
        var panel = new TurnPanelWindow();
        var clicks = 0;
        panel.Clicked += (_, _) => clicks++;
        panel.Present([Code]);

        panel.GetVisualDescendants().OfType<Button>().Single()
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        panel.IsVisible.ShouldBeFalse();
        clicks.ShouldBe(0);
        panel.Close();
    }

    /// <summary>One panel lives as long as the app, so it must follow a theme picked meanwhile, open or not.</summary>
    [AvaloniaFact]
    public void It_follows_the_theme()
    {
        static Color Ground(TurnPanelWindow panel) => ((ISolidColorBrush)panel.Background!).Color;
        static Color Ink(TurnPanelWindow panel) => ((ISolidColorBrush)panel.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text == Code.Body).Foreground!).Color;

        Themes.Apply("paper", null, dark: false);
        var panel = new TurnPanelWindow();
        try
        {
            panel.Present([Code]);
            var before = (Ground(panel), Ink(panel));

            Themes.Apply("mono", null, dark: true);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            (Ground(panel), Ink(panel)).ShouldBe((Tokens.Colors.Deck, Tokens.Colors.InkOnDeck));
            (Ground(panel), Ink(panel)).ShouldNotBe(before);
            panel.IsVisible.ShouldBeTrue();
        }
        finally
        {
            panel.Close();
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Nothing_to_show_hides_it_and_the_next_turn_replaces_it()
    {
        var panel = new TurnPanelWindow();
        panel.Present([Code]);

        panel.Present([]);
        panel.IsVisible.ShouldBeFalse();

        panel.Present([Shell]);
        panel.IsVisible.ShouldBeTrue();
        panel.GetVisualDescendants().OfType<TextBlock>().ShouldNotContain(t => t.Text == "csharp");
        panel.Close();
    }
}
