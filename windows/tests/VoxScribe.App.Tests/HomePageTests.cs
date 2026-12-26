using System.IO;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using VoxScribe.Core;

namespace VoxScribe.AppTests;

public sealed class HomePageTests
{
    private static TranscriptStore Store(int records, bool cleaned = false)
    {
        var store = new TranscriptStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.jsonl"));
        for (var i = 0; i < records; i++)
        {
            store.Add(new TranscriptRecord
            {
                At = DateTimeOffset.Now.AddMinutes(-i),
                Text = "one two three four five",
                AudioSeconds = 2,
                RawText = cleaned ? "one two tree four five" : null,
            });
        }

        return store;
    }

    private static Window Host(HomePage page)
    {
        var window = new Window { Content = page };
        window.Show();
        return window;
    }

    private static IEnumerable<Button> Named(Window w, string name) =>
        w.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public void Shows_the_last_five_dictations_with_copy_and_type_again()
    {
        var window = Host(new HomePage(Store(7), null, _ => { }, _ => Task.CompletedTask));

        Named(window, "Copy").Count().ShouldBe(5);
        Named(window, "Type again").Count().ShouldBe(5);
    }

    [AvaloniaTheory]
    [Xunit.InlineData(false, false, "Hold")]
    [Xunit.InlineData(true, false, "Press")]
    [Xunit.InlineData(false, true, "Double-tap and hold")]
    [Xunit.InlineData(true, true, "Double-tap")]
    public void The_status_line_says_how_the_shortcut_works(bool toggle, bool doubleTap, string gesture)
    {
        var settings = new AppSettings(Path.Combine(Directory.CreateTempSubdirectory().FullName, "settings.json"));
        settings.Update(settings.Data with { PushToTalkToggle = toggle, DoubleTapShortcuts = doubleTap ? [nameof(ShortcutSlot.Raw)] : [] });

        var window = Host(new HomePage(Store(0), settings, _ => { }, _ => Task.CompletedTask));

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        texts.ShouldContain(t => t.EndsWith($" · {gesture} {Panels.Chord(settings.Data.ResolvedPushToTalkKeys)} to dictate", StringComparison.OrdinalIgnoreCase));
        texts.ShouldNotContain(t => t.StartsWith("Hold your", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Both ways, so one of them fails on any PC when the folder is ignored: with a model installed or without.</summary>
    [AvaloniaTheory]
    [Xunit.InlineData(true)]
    [Xunit.InlineData(false)]
    public void The_model_folder_from_the_settings_decides_whether_there_is_a_model(bool complete)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        if (complete)
            foreach (var file in VoxScribe.Speech.ParakeetTranscriber.RequiredFiles) File.WriteAllText(Path.Combine(folder, file), "");
        var settings = new AppSettings(Path.Combine(folder, "settings.json"));
        settings.Update(settings.Data with { ModelDirectory = folder });

        var home = Texts(Host(new HomePage(Store(0), settings, _ => { }, _ => Task.CompletedTask)));
        var speech = Texts(new Window { Content = new SettingsPage(settings, null, SettingsTab.Speech) });

        home.Any(t => t.Contains("Parakeet · local", StringComparison.OrdinalIgnoreCase)).ShouldBe(complete);
        home.Any(t => t.Contains("No speech model", StringComparison.OrdinalIgnoreCase)).ShouldBe(!complete);
        speech.ShouldContain(complete ? "Parakeet ready" : "Model not installed");
        speech.ShouldContain(t => t.Contains(folder));

        static List<string> Texts(Window window)
        {
            window.Show();
            return [.. window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "")];
        }
    }

    [AvaloniaFact]
    public void The_recent_heading_stays_put_while_the_rows_scroll()
    {
        var window = Host(new HomePage(Store(7), null, _ => { }, _ => Task.CompletedTask));

        var scrolled = window.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.GetVisualDescendants().OfType<Button>().Any());
        scrolled.GetVisualDescendants().OfType<TextBlock>().ShouldNotContain(t => t.Text == "Recent");
        Named(window, "Copy").ShouldAllBe(b => scrolled.IsVisualAncestorOf(b));
    }

    [AvaloniaFact]
    public void The_footer_names_each_shortcut_with_its_own_chord()
    {
        var settings = new AppSettings(Path.Combine(Directory.CreateTempSubdirectory().FullName, "s.json"));
        settings.Update(settings.Data with
        {
            PushToTalkKeys = [0x70],
            CleanupPushToTalkKeys = [0x71],
            UndoKeys = null,
            CommandKeys = [0x72, 0x73],
            EditKeys = [0x74],
            OrcaKeys = [0x75, 0x76],
        });
        var window = Host(new HomePage(Store(1), settings, _ => { }, _ => Task.CompletedTask));

        var lines = window.GetVisualDescendants().OfType<TextBlock>()
            .Select(t => string.Concat(t.Inlines?.OfType<Run>().Select(r => r.Text) ?? [])).ToArray();
        foreach (var (label, keys) in new (string, int[]?)[] { ("Raw", [0x70]), ("Cleanup", [0x71]), ("Undo", null), ("Command", [0x72, 0x73]), ("Edit", [0x74]), ("Orca", [0x75, 0x76]) })
            lines.ShouldContain($"{Shell.Caps(label)} {Shell.Caps(Panels.Chord(keys))}");
    }

    /// <summary>The smallest window the app allows, with three long keys on every shortcut, in each theme's type.</summary>
    [AvaloniaFact]
    public void Every_shortcut_stays_in_the_smallest_window()
    {
        int[] chord = [0xA2, 0xA0, 0xA5];
        var settings = new AppSettings(Path.Combine(Directory.CreateTempSubdirectory().FullName, "s.json"));
        settings.Update(settings.Data with
        {
            PushToTalkKeys = chord,
            CleanupPushToTalkKeys = chord,
            UndoKeys = chord,
            CommandKeys = chord,
            EditKeys = chord,
            OrcaKeys = chord,
        });
        try
        {
            foreach (var theme in Themes.All)
            {
                Themes.Apply(theme.Id, null, false);
                var composition = new VoxScribe.App.Composition(
                    settings, new DictionaryFile(Path.Combine(Directory.CreateTempSubdirectory().FullName, "d.txt")), Store(5),
                    engine: null, platformAvailable: false, injector: null, readAloud: null, claude: null);
                var window = new MainWindow(composition) { Width = Tokens.Size.MainMinWidth, Height = Tokens.Size.MainMinHeight, ExitAllowed = true };
                window.Show();

                var shown = window.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Children.Count == Enum.GetValues<ShortcutSlot>().Length);
                foreach (var line in shown.Children)
                {
                    var corner = line.TranslatePoint(new Point(line.Bounds.Width, line.Bounds.Height), window)!.Value;
                    corner.X.ShouldBeLessThanOrEqualTo(window.Width, theme.Id);
                    corner.Y.ShouldBeLessThanOrEqualTo(window.Height, theme.Id);
                    line.Bounds.Width.ShouldBeGreaterThan(0, theme.Id);
                }

                window.Close();
            }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Words_this_week_are_counted_from_history()
    {
        var window = Host(new HomePage(Store(7), null, _ => { }, _ => Task.CompletedTask));

        window.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.Inlines?.OfType<Run>().Any(r => r.Text == "35") == true)
            .ShouldBeTrue("7 dictations × 5 words");
    }

    [AvaloniaFact]
    public void A_cleaned_dictation_is_badged_clean()
    {
        var window = Host(new HomePage(Store(1, cleaned: true), null, _ => { }, _ => Task.CompletedTask));

        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "CLEAN").ShouldBeTrue();
    }

    [AvaloniaFact]
    public void An_edited_record_is_badged_edit_not_clean()
    {
        var store = new TranscriptStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.jsonl"));
        store.Add(new TranscriptRecord
        {
            At = DateTimeOffset.Now,
            Text = "the build passes",
            RawText = "traduis en anglais",
            Edited = true,
        });

        var window = Host(new HomePage(store, null, _ => { }, _ => Task.CompletedTask));

        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "EDIT").ShouldBeTrue();
        window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "CLEAN").ShouldBeFalse();
    }

    [AvaloniaFact]
    public void See_all_opens_history()
    {
        AppPage? went = null;
        var window = Host(new HomePage(Store(1), null, p => went = p, _ => Task.CompletedTask));

        var link = window.GetVisualDescendants().OfType<Button>()
            .First(b => b.Content is string s && s.StartsWith("See all", StringComparison.Ordinal));
        link.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        went.ShouldBe(AppPage.History);
    }

    [AvaloniaFact]
    public void Empty_history_says_so()
    {
        var window = Host(new HomePage(Store(0), null, _ => { }, _ => Task.CompletedTask));

        window.GetVisualDescendants().OfType<Silkscreen>().Any(s => s.Text == "NO DICTATIONS YET").ShouldBeTrue();
    }

    [AvaloniaFact]
    public void The_cleanup_line_caps_its_words_but_keeps_the_seconds_lowercase()
    {
        var store = new TranscriptStore(Path.Combine(Directory.CreateTempSubdirectory().FullName, "t.jsonl"));
        store.Add(new TranscriptRecord { At = DateTimeOffset.Now, Text = "one two three", AudioSeconds = 2, CleanupSeconds = 0.7 });
        try
        {
            Themes.Apply("mono", null, false); // Mono is an uppercase theme.
            var window = Host(new HomePage(store, null, _ => { }, _ => Task.CompletedTask));

            var text = window.GetVisualDescendants().OfType<TextBlock>()
                .Select(t => t.Text)
                .First(t => t?.Contains("FAILED THIS WEEK", StringComparison.Ordinal) == true)!;

            text.ShouldContain("MEDIAN", Case.Sensitive);
            text.ShouldContain("0.7s", Case.Sensitive);
            text.ShouldNotContain("0.7S", Case.Sensitive);
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Builds_in_every_theme_light_and_dark()
    {
        try
        {
            foreach (var theme in Themes.All)
                foreach (var dark in new[] { false, true })
                {
                    Themes.Apply(theme.Id, null, dark);
                    Should.NotThrow(() => Host(new HomePage(Store(3, cleaned: true), null, _ => { }, _ => Task.CompletedTask)), theme.Id);
                }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }
}
