using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.App.Views;
using VoxScribe.Core;
using VoxScribe.Dictionary;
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
        var failed = new FailedDictations(Path.Combine(_dir, "failed"), new VoxScribe.Testing.FakeTranscriber("hello"), () => [], () => false);
        failed.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), new float[1600]));
        var window = Show(new TranscriptionsView(new TranscriptStore(path), failed));

        Click(window, "RETRY");

        Told(window).ShouldBeTrue();
        failed.Count.ShouldBe(1);
        window.Close();
    }
}
