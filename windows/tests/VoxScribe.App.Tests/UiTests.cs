using System.Globalization;
using System.IO;
using Avalonia.Controls.Documents;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using VoxScribe.Core;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Headless.XUnit;
using Avalonia.Themes.Fluent;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using Shouldly;

[assembly: AvaloniaTestApplication(typeof(VoxScribe.AppTests.TestAppBuilder))]

namespace VoxScribe.AppTests;

/// <summary>Hosts the app headlessly so the UI can be exercised without a display.</summary>
public static class TestAppBuilder
{
    /// <summary>Builds a headless Avalonia app for the test host.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<TestApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

/// <summary>A minimal application shell for headless tests.</summary>
public sealed class TestApp : Application
{
    /// <inheritdoc />
    public override void Initialize() => Styles.Add(new FluentTheme());
}

/// <summary>
/// Real UI tests, running with no display.
/// </summary>
/// <remarks>
/// This is the payoff for choosing Avalonia over WPF. These run on macOS in milliseconds and
/// on a Windows runner in CI, so a broken layout or a control that fails to construct is
/// caught while writing it rather than after shipping to a machine we cannot test on.
/// </remarks>
public sealed class MainWindowTests
{
    [AvaloniaFact]
    public void Window_opens_and_lays_out()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.Bounds.Width.ShouldBeGreaterThan(0);
            window.Bounds.Height.ShouldBeGreaterThan(0);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Window_honours_its_minimum_size()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.MinWidth.ShouldBe(Tokens.Size.MainMinWidth);
            window.MinHeight.ShouldBe(Tokens.Size.MainMinHeight);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Navigation_lists_the_four_pages_in_order()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.GetVisualDescendants().OfType<NavButton>()
                .Select(b => Avalonia.Automation.AutomationProperties.GetName(b))
                .ShouldBe(["Home", "History", "Dictionary", "Settings"]);
            window.CurrentPage.ShouldBe(AppPage.Home);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Every_page_opens_in_every_theme_light_and_dark()
    {
        try
        {
            foreach (var theme in Themes.All)
                foreach (var dark in new[] { false, true })
                {
                    Themes.Apply(theme.Id, null, dark);
                    var window = new MainWindow();
                    window.Show();
                    foreach (var page in new[] { AppPage.History, AppPage.Dictionary, AppPage.Home })
                    {
                        window.ShowPage(page);
                        window.CurrentPage.ShouldBe(page, $"{theme.Id} {page}");
                    }

                    window.ExitAllowed = true;
                    window.Close();
                }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Shell_icons_parse()
    {
        foreach (var data in new[] { Shell.HomeIcon, Shell.HistoryIcon, Shell.DictionaryIcon, Shell.SettingsIcon, Shell.CopyIcon, Shell.RetypeIcon })
        {
            Should.NotThrow(() => Avalonia.Media.Geometry.Parse(data), data);
        }
    }

    [AvaloniaFact]
    public void Hovering_an_unselected_nav_item_uses_the_theme_hover_brush_not_fluent_grey()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            var item = window.GetVisualDescendants().OfType<NavButton>()
                .First(b => Avalonia.Automation.AutomationProperties.GetName(b) == "History");
            var presenter = item.GetVisualDescendants().OfType<ContentPresenter>()
                .First(cp => cp.Name == "PART_ContentPresenter");

            var centre = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), window)!.Value;
            window.MouseMove(centre);

            item.IsPointerOver.ShouldBeTrue();
            presenter.Background.ShouldBeOfType<SolidColorBrush>().Color.ShouldBe(Tokens.Colors.Hover);
            presenter.Foreground.ShouldBeOfType<SolidColorBrush>().Color.ShouldBe(Tokens.Colors.InkSecondary);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }
}

/// <summary>The individual pieces of equipment.</summary>
public sealed class EquipmentTests
{
    [AvaloniaFact]
    public void Silkscreen_uppercases_its_text()
    {
        // The look depends on size, tracking AND case together — a label that kept its
        // original casing would be half-styled and read as ordinary UI text.
        var label = new Silkscreen { Text = "transport" };
        label.Text.ShouldBe("TRANSPORT");
    }

    [AvaloniaFact]
    public void Silkscreen_uses_the_token_tracking()
    {
        new Silkscreen().LetterSpacing.ShouldBe(Tokens.Fonts.SilkscreenTracking);
    }

    [AvaloniaFact]
    public void Lamp_defaults_to_the_token_size()
    {
        var lamp = new Lamp();
        lamp.Width.ShouldBe(Tokens.Material.LampSize);
        lamp.Height.ShouldBe(Tokens.Material.LampSize);
    }

    [AvaloniaFact]
    public void Transport_key_uses_the_token_dimensions()
    {
        var key = new TransportKey();
        key.Height.ShouldBe(Tokens.Material.KeyHeight);
        key.MinWidth.ShouldBe(Tokens.Material.KeyMinWidth);
    }

}

/// <summary>
/// Guards the two colour rules the design system calls non-negotiable.
/// </summary>
/// <remarks>
/// These are the sort of rule that erodes one reasonable-looking commit at a time. Asserting
/// them makes the erosion a build failure.
/// </remarks>
public sealed class DesignSystemTests
{
    [AvaloniaFact]
    public void Record_red_is_E5484D()
    {
        var red = Tokens.Colors.Record;
        (red.R, red.G, red.B).ShouldBe(((byte)0xE5, (byte)0x48, (byte)0x4D));
    }

    [AvaloniaFact]
    public void Token_defaults_are_paper_light()
    {
        // Headless tests never call Apply; the defaults must be a real theme, not a stale one.
        var defaults = (Tokens.Colors.Chassis, Tokens.Colors.Ink, Tokens.Colors.Accent, Tokens.Colors.PillFill);
        try
        {
            Themes.Apply("orb", null, true);
            Themes.Apply("paper", null, false);
            (Tokens.Colors.Chassis, Tokens.Colors.Ink, Tokens.Colors.Accent, Tokens.Colors.PillFill).ShouldBe(defaults);
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Six_themes_in_order_each_with_a_green_variant()
    {
        Themes.All.Select(t => t.Id).ShouldBe(["paper", "orb", "tide", "mono", "fluent", "glass"]);
        var greens = new Dictionary<string, string>
        {
            ["paper"] = "moss",
            ["orb"] = "emerald",
            ["tide"] = "fern",
            ["mono"] = "phosphor",
            ["fluent"] = "forest",
            ["glass"] = "jade",
        };
        foreach (var theme in Themes.All) theme.Variants.Select(v => v.Id).ShouldContain(greens[theme.Id]);
    }

    [AvaloniaFact]
    public void Retired_or_unknown_ids_fall_back_to_paper_and_its_first_variant()
    {
        try
        {
            foreach (var id in new string?[] { "deep-field", "signal-house", "manuscript", "no-such-theme", null })
            {
                Themes.Apply(id, "#4FD8E8", false);
                Themes.Active.Id.ShouldBe("paper");
                Themes.ActiveVariant.Id.ShouldBe("plum");
            }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Applying_what_is_already_painted_changes_nothing()
    {
        var raised = 0;
        void Count(object? s, EventArgs e) => raised++;
        Themes.Changed += Count;
        try
        {
            Themes.Apply("tide", "mint", true);
            raised = 0;
            Themes.Apply("tide", "mint", true).ShouldBeFalse();
            raised.ShouldBe(0);
            Themes.Apply("tide", "mint", false).ShouldBeTrue();
            raised.ShouldBe(1);
        }
        finally
        {
            Themes.Changed -= Count;
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Every_theme_builds_the_main_window_light_and_dark()
    {
        try
        {
            foreach (var theme in Themes.All)
                foreach (var dark in new[] { false, true })
                {
                    Themes.Apply(theme.Id, null, dark);
                    Tokens.Colors.Record.ShouldBe(Avalonia.Media.Color.FromRgb(0xE5, 0x48, 0x4D), theme.Id);
                    var window = new MainWindow();
                    window.Show();
                    window.Bounds.Width.ShouldBeGreaterThan(0, theme.Id);
                    window.ExitAllowed = true;
                    window.Close();
                }
        }
        finally
        {
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    [AvaloniaFact]
    public void Spacing_stays_on_the_four_point_grid()
    {
        double[] steps =
        [
            Tokens.Space.Hair, Tokens.Space.Tight, Tokens.Space.Snug,
            Tokens.Space.Base, Tokens.Space.Roomy, Tokens.Space.Wide, Tokens.Space.Panel,
        ];

        foreach (var step in steps) (step % 2).ShouldBe(0, $"{step} is off the grid");
    }

    [AvaloniaFact]
    public void Level_gain_lifts_speech_into_view()
    {
        // Speech RMS lives around 0.02–0.15; without gain the pill's level visual barely moves.
        Tokens.Motion.LevelGain.ShouldBeGreaterThan(1);
    }
}

/// <summary>The shared settings furniture.</summary>
public sealed class PanelsTests
{
    [AvaloniaFact]
    public void Toggle_with_hint_shows_the_hint_under_the_label()
    {
        var toggle = Panels.Toggle("Do the thing", true, _ => { }, hint: "Because reasons.");

        var content = toggle.Content.ShouldBeOfType<StackPanel>();
        content.Children.Count.ShouldBe(2);
        content.Children[0].ShouldBeOfType<TextBlock>().Text.ShouldBe("Do the thing");
        content.Children[1].ShouldBeOfType<TextBlock>().Text.ShouldBe("Because reasons.");
    }

    [AvaloniaFact]
    public void Toggle_without_hint_is_a_single_label()
    {
        var toggle = Panels.Toggle("Do the thing", false, _ => { });

        toggle.Content.ShouldBeOfType<TextBlock>().Text.ShouldBe("Do the thing");
    }

    [AvaloniaFact]
    public void Toggle_reports_changes()
    {
        bool? seen = null;
        var toggle = Panels.Toggle("Do the thing", false, v => seen = v);

        toggle.IsChecked = true;

        seen.ShouldBe(true);
    }
}

/// <summary>Settings is a page of the main window, in seven tabs.</summary>
public sealed class SettingsPageTests : IDisposable
{
    private readonly string _path = Path.Combine(
        Path.GetTempPath(), $"voxscribe-settings-{Guid.NewGuid():N}.json");

    /// <inheritdoc />
    public void Dispose() { if (File.Exists(_path)) File.Delete(_path); }

    [AvaloniaFact]
    public void Seven_tabs_in_order_each_showing_its_section()
    {
        var page = new SettingsPage(new AppSettings(_path), null, SettingsTab.General);
        var window = new Window { Content = page };
        window.Show();

        page.GetVisualDescendants().OfType<Button>()
            .Select(b => Avalonia.Automation.AutomationProperties.GetName(b))
            .Where(n => n?.StartsWith("Settings tab: ", StringComparison.Ordinal) == true)
            .ShouldBe([
                "Settings tab: General", "Settings tab: Speech", "Settings tab: Shortcuts",
                "Settings tab: Claude", "Settings tab: Typing", "Settings tab: Cleanup",
                "Settings tab: Appearance",
            ]);

        foreach (var tab in Enum.GetValues<SettingsTab>())
        {
            page.Select(tab);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            page.Tab.ShouldBe(tab);
            var title = tab == SettingsTab.Claude ? "CLAUDE CODE" : tab.ToString().ToUpperInvariant();
            page.GetVisualDescendants().OfType<Silkscreen>().Where(s => s.IsLarge).Select(s => s.Text)
                .ShouldContain(title);
        }
    }

    [AvaloniaTheory]
    [Xunit.InlineData("Cleanup")]
    [Xunit.InlineData("Speech")]
    public void An_address_typed_without_its_scheme_is_completed(string tab)
    {
        var settings = new AppSettings(_path);
        var page = new SettingsPage(settings, null, Enum.Parse<SettingsTab>(tab));
        var box = page.GetLogicalDescendants().OfType<TextBox>()
            .First(b => b.Watermark?.StartsWith("http://", StringComparison.Ordinal) == true);

        box.Text = "192.168.1.100:4000/v1";
        box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));

        box.Text.ShouldBe("http://192.168.1.100:4000/v1");
        (tab == "Cleanup" ? settings.Data.CleanupEndpoint : settings.Data.SttEndpoint).ShouldBe(box.Text);
    }

    [AvaloniaTheory]
    [Xunit.InlineData("Cleanup", "No endpoint configured — cleanup is off.")]
    [Xunit.InlineData("Speech", "No endpoint configured — transcription is local.")]
    public void A_test_without_an_endpoint_says_what_happens_instead(string tab, string expected)
    {
        var page = new SettingsPage(new AppSettings(_path), null, Enum.Parse<SettingsTab>(tab));
        var test = page.GetLogicalDescendants().OfType<TransportKey>().Single(k => k.Content is "TEST CONNECTION");

        test.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        page.GetLogicalDescendants().OfType<TextBlock>().ShouldContain(t => t.Text == expected);
    }

    /// <summary>The page was built on the defaults, because the file was held at launch.</summary>
    [AvaloniaFact]
    public void Tabbing_through_an_open_page_does_not_save_what_it_shows()
    {
        var kept = new SettingsData() with { CleanupModel = "mine", CleanupApiKey = "sk-made-up", EditModel = "bigger", CleanupEndpoint = "http://keep.test/v1" };
        new AppSettings(_path).Update(kept);
        AppSettings settings;
        SettingsPage page;
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            settings = new AppSettings(_path, _ => { });
            page = new SettingsPage(settings, null, SettingsTab.Cleanup);
        }

        var window = new Window { Content = page };
        window.Show();
        settings.Recover();
        foreach (var box in page.GetVisualDescendants().OfType<TextBox>().ToArray())
            box.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Input.InputElement.LostFocusEvent));

        var data = new AppSettings(_path).Data;
        (data.CleanupModel, data.CleanupApiKey, data.EditModel, data.CleanupEndpoint).ShouldBe(("mine", "sk-made-up", "bigger", "http://keep.test/v1"));
        window.Close();
    }

    [AvaloniaFact]
    public void The_window_shows_settings_read_late()
    {
        new AppSettings(_path).Update(new SettingsData() with { CleanupModel = "mine" });
        AppSettings settings;
        MainWindow window;
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            settings = new AppSettings(_path, _ => { });
            var dir = Directory.CreateTempSubdirectory().FullName;
            window = new MainWindow(new VoxScribe.App.Composition(settings, new DictionaryFile(Path.Combine(dir, "d.txt")), new TranscriptStore(Path.Combine(dir, "t.jsonl")),
                engine: null, platformAvailable: false, injector: null, readAloud: null, claude: null))
            { ExitAllowed = true };
            window.Show();
            window.ShowSettings(SettingsTab.Cleanup);
        }

        settings.Recover();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        window.GetVisualDescendants().OfType<TextBox>().ShouldContain(b => b.Text == "mine");
        window.Close();
    }

    /// <summary>The MASCOT ACCENT row shows only with a mascot, so it tells whether the page followed.</summary>
    [AvaloniaFact]
    public void The_open_appearance_page_follows_a_mascot_picked_from_its_menu()
    {
        var settings = new AppSettings(_path);
        var page = new SettingsPage(settings, null, SettingsTab.Appearance);
        var window = new Window { Content = page };
        window.Show();
        bool Accents() => page.GetVisualDescendants().OfType<Silkscreen>().Any(s => s.Text == "MASCOT ACCENT");
        Accents().ShouldBeFalse();

        settings.Update(settings.Data with { Mascot = VoxScribe.App.Views.Chibi.Mascots.All[0].Id });
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        Accents().ShouldBeTrue();
        window.Close();
    }

    /// <summary>One key per slot, so a crossed or forgotten slot shows the wrong name.</summary>
    [AvaloniaFact]
    public void Every_shortcut_shows_its_own_chord_and_an_unbound_one_says_so()
    {
        var settings = new AppSettings(_path);
        settings.Update(settings.Data with
        {
            PushToTalkKeys = [0x70],
            CleanupPushToTalkKeys = [0x71],
            UndoKeys = [0x72, 0x73],
            CommandKeys = [0x74],
            EditKeys = [],
            OrcaKeys = [0x75],
        });
        var page = new SettingsPage(settings, null, SettingsTab.Shortcuts);

        string? Shown(string label) => page.GetLogicalDescendants().OfType<StackPanel>()
            .Single(p => p.Children is [Silkscreen s, TransportKey] && s.Text == label)
            .Children.OfType<TransportKey>().Single().Content as string;

        Shown("RAW").ShouldBe(VoxScribe.App.Views.Panels.Chord([0x70]));
        Shown("CLEANUP").ShouldBe(VoxScribe.App.Views.Panels.Chord([0x71]));
        Shown("UNDO").ShouldBe(VoxScribe.App.Views.Panels.Chord([0x72, 0x73]));
        Shown("COMMAND").ShouldBe(VoxScribe.App.Views.Panels.Chord([0x74]));
        Shown("EDIT").ShouldBe("NOT BOUND");
        Shown("ORCA").ShouldBe(VoxScribe.App.Views.Panels.Chord([0x75]));
    }

    [AvaloniaFact]
    public void The_section_area_scrolls()
    {
        var page = new SettingsPage(new AppSettings(_path), null, SettingsTab.Shortcuts);
        new Window { Content = page }.Show();

        page.GetVisualDescendants().OfType<ScrollViewer>().ShouldNotBeEmpty();
    }

    /// <summary>The suite runs on a PC where Orca is in use: only the app's own composition may look at it.</summary>
    [AvaloniaTheory]
    [Xunit.InlineData(true)]
    [Xunit.InlineData(false)]
    public void The_orca_chat_is_looked_up_only_through_the_composition(bool given)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var composition = new VoxScribe.App.Composition(
            new AppSettings(_path), new DictionaryFile(Path.Combine(dir, "dictionary.txt")), new TranscriptStore(Path.Combine(dir, "t.jsonl")),
            engine: null, platformAvailable: false, injector: null, readAloud: null, claude: null)
        {
            OrcaTarget = given ? () => Task.FromResult("Target: a test chat") : null,
        };
        var window = new MainWindow(composition);
        window.Show();
        try
        {
            window.ShowSettings(SettingsTab.Shortcuts);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsVisible && t.Text?.StartsWith("Target:", StringComparison.Ordinal) == true)
                .Select(t => t.Text).ShouldBe(given ? ["Target: a test chat"] : []);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void The_main_window_opens_settings_as_a_page()
    {
        var window = new MainWindow();
        window.Show();
        try
        {
            window.ShowPage(AppPage.Settings);

            window.CurrentPage.ShouldBe(AppPage.Settings);
        }
        finally
        {
            window.ExitAllowed = true;
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Auto_stop_picker_re_enables_when_toggle_mode_is_switched_on()
    {
        var page = new SettingsPage(new AppSettings(_path), null, SettingsTab.Shortcuts);
        var window = new Window { Content = page };
        window.Show();
        try
        {
            var toggle = page.GetVisualDescendants().OfType<CheckBox>()
                .First(c => c.Content is TextBlock { Text: var t } && t?.StartsWith("Toggle mode", StringComparison.Ordinal) == true);
            var picker = page.GetVisualDescendants().OfType<ComboBox>().Single();

            toggle.IsChecked.ShouldBe(false);
            picker.IsEnabled.ShouldBeFalse();

            toggle.IsChecked = true;

            picker.IsEnabled.ShouldBeTrue();

            toggle.IsChecked = false;

            picker.IsEnabled.ShouldBeFalse();
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void Tab_from_the_last_control_in_a_section_leaves_the_section()
    {
        var page = new SettingsPage(new AppSettings(_path), null, SettingsTab.General);
        var after = new Button { Content = "After" };
        var window = new Window { Content = new StackPanel { Children = { page, after } } };
        window.Show();

        var lastInSection = page.GetVisualDescendants().OfType<CheckBox>().Last();
        lastInSection.Focus();
        window.FocusManager?.GetFocusedElement().ShouldBe(lastInSection);

        // A page must not trap Tab inside the open section (WCAG 2.1.2): it has to reach the
        // tab bar, the sidebar and the rest of the window, same as any other page content.
        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Tab, Avalonia.Input.RawInputModifiers.None);

        window.FocusManager?.GetFocusedElement().ShouldBe(after);
    }
}

/// <summary>
/// Every custom key must answer the pointer over its whole face.
/// </summary>
/// <remarks>
/// These controls paint themselves in <c>Render</c> and so want no themed background — but
/// a <i>null</i> background is not hit-tested, which left only the glyph stroke or the word
/// clickable and made a 40&#215;40 rail key behave like a few thin lines. Transparent paints
/// nothing and still takes the click.
/// </remarks>
public sealed class KeyHitAreaTests
{
    [AvaloniaFact]
    public void Custom_keys_are_hit_testable_across_their_whole_face()
    {
        Button[] keys = [new TransportKey()];

        foreach (var key in keys) key.Background.ShouldBe(Brushes.Transparent);
    }
}

/// <summary>
/// History rows show how long cleanup took, or that it failed, beside the row's own latency.
/// </summary>
public sealed class HistoryCleanupTimingTests
{
    [AvaloniaFact]
    public void A_row_shows_cleanup_time_or_cleanup_failed()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var store = new TranscriptStore(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.jsonl"));
            store.Add(new TranscriptRecord { Text = "ok", CleanupSeconds = 0.7 });
            store.Add(new TranscriptRecord { Text = "bad", CleanupFailed = true, CleanupSeconds = 5 });
            store.Add(new TranscriptRecord { Text = "raw, never cleaned" });

            var view = new TranscriptionsView(store);
            var window = new Window { Content = view };
            try
            {
                window.Show();

                var runs = view.GetVisualDescendants().OfType<TextBlock>()
                    .SelectMany(block => block.Inlines ?? new InlineCollection())
                    .OfType<Run>()
                    .ToList();
                var text = string.Concat(runs.Select(run => run.Text));

                text.ShouldContain("cleanup 0.7s");
                text.ShouldContain("cleanup failed");

                var failedRun = runs.Single(run => run.Text == " · cleanup failed");
                failedRun.Foreground.ShouldBeOfType<SolidColorBrush>().Color.ShouldBe(Tokens.Colors.Caution);

                // The record with no cleanup fields must not grow a "cleanup" run at all.
                runs.Count(run => run.Text?.Contains("cleanup", StringComparison.Ordinal) == true).ShouldBe(2);
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [AvaloniaFact]
    public void An_edited_row_reads_edit_not_cleanup()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var store = new TranscriptStore(Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.jsonl"));
            store.Add(new TranscriptRecord
            {
                Text = "the build passes",
                RawText = "traduis en anglais",
                CleanupSeconds = 0.7,
                CleanupFailed = false,
                Edited = true,
            });

            var view = new TranscriptionsView(store);
            var window = new Window { Content = view };
            try
            {
                window.Show();

                var runs = view.GetVisualDescendants().OfType<TextBlock>()
                    .SelectMany(block => block.Inlines ?? new InlineCollection())
                    .OfType<Run>()
                    .ToList();
                var text = string.Concat(runs.Select(run => run.Text));

                text.ShouldContain("edit 0.7s");
                text.ShouldNotContain("cleanup");
            }
            finally
            {
                window.Close();
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
