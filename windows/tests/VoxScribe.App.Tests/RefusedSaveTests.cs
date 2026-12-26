using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Views;
using VoxScribe.App.Views.Chibi;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.App.Tests;

/// <summary>A click whose save the disk refuses says so, and leaves the app and the list as they were.</summary>
/// <remarks>A directory takes the temp path of the save, as in <c>AtomicSaveTests</c>.</remarks>
public sealed class RefusedSaveTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("vox-refused-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Refuse(string name)
    {
        Directory.CreateDirectory(Path.Combine(_dir, name + ".tmp"));
        return Path.Combine(_dir, name);
    }

    private void Allow(string name) => Directory.Delete(Path.Combine(_dir, name + ".tmp"));

    private static void Click(Control root, string content)
    {
        root.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, content)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static bool Told(Control root) => root.GetVisualDescendants().OfType<TextBlock>()
        .Any(t => t.IsEffectivelyVisible && t.Text?.StartsWith("Not saved", StringComparison.Ordinal) == true);

    private static Window Show(Control view)
    {
        var window = view as Window ?? new Window { Width = 900, Height = 600, Content = view };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void History_delete()
    {
        var store = new TranscriptStore(Path.Combine(_dir, "t.jsonl"));
        store.Add(new TranscriptRecord { Text = "kept" });
        Refuse("t.jsonl");
        var window = Show(new TranscriptionsView(store));

        Click(window, "DELETE");
        Told(window).ShouldBeTrue();
        store.Records.ShouldHaveSingleItem();

        Allow("t.jsonl");
        Click(window, "DELETE");
        Told(window).ShouldBeFalse();
        store.Records.ShouldBeEmpty();
        window.Close();
    }

    private (AppSettings Settings, FileStream Held) HeldSettings(string? mascot = "")
    {
        var path = Path.Combine(_dir, "settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { Mascot = mascot is null ? null : Mascots.All[0].Id });
        return (settings, new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None));
    }

    private static DictationEngine Engine() => new(
        FakeAudioCapture.Tone(1), new FakeHotkeySource(), new FakeTranscriber("hello"), new RecordingTextInjector(), () => []);

    [AvaloniaFact]
    public void Settings_page()
    {
        var (settings, held) = HeldSettings();
        using var _ = held;
        var window = Show(new SettingsPage(settings, null, SettingsTab.General));
        CheckBox History() => window.GetVisualDescendants().OfType<CheckBox>().First();
        var before = settings.Data;

        History().IsChecked = !History().IsChecked;
        Dispatcher.UIThread.RunJobs();
        Told(window).ShouldBeTrue();
        settings.Data.ShouldNotBe(before, "the change works for now");
        var again = Show(new SettingsPage(settings, null, SettingsTab.General));
        Told(again).ShouldBeTrue("a theme pick builds a new page");
        again.Close();

        held.Dispose();
        History().IsChecked = !History().IsChecked;
        Dispatcher.UIThread.RunJobs();
        Told(window).ShouldBeFalse();
        window.Close();
    }

    [AvaloniaFact]
    public async Task Mascot_drag_and_menu()
    {
        var (settings, held) = HeldSettings();
        using var _ = held;
        await using var engine = Engine();
        var hud = new HudWindow(engine, settings, () => { }, () => { });
        hud.Show();
        Dispatcher.UIThread.RunJobs();
        var face = hud.GetVisualDescendants().OfType<Control>().Single(c => c.ContextMenu is not null);

        // A drag ends here too: the move loop returns at once without a real screen.
        hud.MouseDown(face.TranslatePoint(new Point(face.Bounds.Width / 2, face.Bounds.Height / 2), hud)!.Value, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        settings.Data.MascotX.ShouldNotBeNull();
        engine.Notice.ShouldStartWith("Setting not saved");
        engine.ReportNotice("");

        face.ContextMenu!.Items.OfType<MenuItem>().Single(i => Equals(i.Header, "Hide mascot"))
            .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        settings.Data.MascotHidden.ShouldBeTrue();
        engine.Notice.ShouldStartWith("Setting not saved");
        hud.Close();
    }

    /// <summary>The tray and the Claude Code band save through this; the tray itself has no headless form.</summary>
    [AvaloniaFact]
    public async Task Tray_switch_with_no_mascot_shows_the_pill()
    {
        var (settings, held) = HeldSettings(mascot: null);
        using var _ = held;
        await using var engine = Engine();
        var hud = new HudWindow(engine, settings, () => { }, () => { });
        var line = ((Canvas)((Panel)hud.Content!).Children[1]).Children.OfType<TextBlock>().Single();
        await Task.Delay(100);
        Dispatcher.UIThread.RunJobs();
        hud.IsVisible.ShouldBeFalse();

        Composition.SaveSetting(settings, engine, settings.Data with { Conversation = true }).ShouldBeFalse();
        for (var i = 0; i < 100 && string.IsNullOrEmpty(line.Text); i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        hud.IsVisible.ShouldBeTrue();
        line.Text.ShouldNotBeNull().ShouldStartWith("Setting not saved");
        Composition.SaveSetting(settings, null, settings.Data with { Conversation = false }).ShouldBeFalse();
        hud.Close();
    }

    [AvaloniaTheory]
    [InlineData("OFF")]
    [InlineData("DELETE")]
    public void Dictionary_row(string button)
    {
        var file = new DictionaryFile(Path.Combine(_dir, "d.txt"));
        file.Add(DictionaryEntry.Term("Anthropic"));
        Refuse("d.txt");
        var window = Show(new DictionaryView(file, new TranscriptStore(Path.Combine(_dir, "t.jsonl"))));

        Click(window, button);

        Told(window).ShouldBeTrue();
        file.Entries.ShouldHaveSingleItem().IsEnabled.ShouldBeTrue();
        window.Close();
    }

    [AvaloniaFact]
    public void Dictionary_editor_stays_open_with_what_was_typed()
    {
        var file = new DictionaryFile(Refuse("d.txt"));
        var editor = new DictionaryEditorWindow(DictionaryEntry.Term("Vercel"));
        editor.Saved += (_, entry) => file.Add(entry);
        Show(editor);

        Click(editor, "SAVE");
        Told(editor).ShouldBeTrue();
        editor.IsVisible.ShouldBeTrue();

        Allow("d.txt");
        Click(editor, "SAVE");
        editor.IsVisible.ShouldBeFalse();
        file.Entries.ShouldHaveSingleItem().Write.ShouldBe("Vercel");
    }

    /// <summary>The rule is saved and the dictation is not: the second try adds the rule once.</summary>
    [AvaloniaFact]
    public void Fix_stays_open_and_adds_its_rule_once()
    {
        var file = new DictionaryFile(Path.Combine(_dir, "d.txt"));
        var store = new TranscriptStore(Path.Combine(_dir, "t.jsonl"));
        var record = new TranscriptRecord { Text = "je teste cube cuttle ce soir" };
        store.Add(record);
        Refuse("t.jsonl");
        var fix = new FixWindow(record, file);
        fix.Saved += (_, saved) => store.Update(saved);
        Show(fix);
        fix.GetVisualDescendants().OfType<TextBox>().First().Text = "je teste kubectl ce soir";
        Dispatcher.UIThread.RunJobs();
        fix.GetVisualDescendants().OfType<CheckBox>().Single().IsChecked = true;

        Click(fix, "SAVE");
        Told(fix).ShouldBeTrue();
        fix.IsVisible.ShouldBeTrue();
        store.Records.ShouldHaveSingleItem().Text.ShouldBe(record.Text);

        Allow("t.jsonl");
        Click(fix, "SAVE");
        fix.IsVisible.ShouldBeFalse();
        store.Records.ShouldHaveSingleItem().Text.ShouldBe("je teste kubectl ce soir");
        file.Entries.ShouldHaveSingleItem();
    }

    /// <summary>The text would only be in memory, and its audio gone.</summary>
    [AvaloniaFact]
    public void Retry_keeps_the_audio_while_the_history_is_held()
    {
        var path = Path.Combine(_dir, "t.jsonl");
        File.WriteAllText(path, "");
        using var held = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        var failed = new FailedDictations(Path.Combine(_dir, "failed"), new FakeTranscriber("hello"), () => [], () => false);
        failed.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), new float[1600]));
        var window = Show(new TranscriptionsView(new TranscriptStore(path), failed));

        Click(window, "RETRY");

        Told(window).ShouldBeTrue();
        failed.Count.ShouldBe(1);
        window.Close();
    }
}
