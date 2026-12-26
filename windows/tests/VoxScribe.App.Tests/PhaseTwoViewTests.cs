using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.App.Design;
using VoxScribe.App.Views;
using VoxScribe.App.Views.Chibi;
using VoxScribe.App.Views.Pill;
using VoxScribe.App.Views.Settings;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.App.Tests;

public sealed class PhaseTwoViewTests
{
    private static string Temp(string extension) => Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.{extension}");

    private static T[] All<T>(Control root) => [.. root.GetVisualDescendants().OfType<T>()];

    private static void Click(Button button)
    {
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static (FixWindow Window, DictionaryFile Dictionary, List<TranscriptRecord> Saved) Fix(string text)
    {
        var dictionary = new DictionaryFile(Temp("txt"));
        var window = new FixWindow(new TranscriptRecord { Text = text }, dictionary);
        var saved = new List<TranscriptRecord>();
        window.Saved += (_, record) => saved.Add(record);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, dictionary, saved);
    }

    private static void Type(Window window, string text)
    {
        All<TextBox>(window)[0].Text = text;
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void A_corrected_word_becomes_a_rule_and_the_dictation_is_updated()
    {
        var (window, dictionary, saved) = Fix("je teste cube cuttle ce soir");
        Type(window, "je teste kubectl ce soir");
        All<CheckBox>(window).ShouldHaveSingleItem().IsChecked = true;
        Click(All<Button>(window).Single(b => Equals(b.Content, "SAVE")));

        saved.ShouldHaveSingleItem().Text.ShouldBe("je teste kubectl ce soir");
        dictionary.Entries.ShouldHaveSingleItem().ToFileLine().ShouldBe("cube cuttle -> kubectl");
    }

    [AvaloniaFact]
    public void Fixing_a_common_french_word_makes_no_rule_by_itself()
    {
        var (window, dictionary, saved) = Fix("cette homme");
        Type(window, "cet homme");
        Click(All<Button>(window).Single(b => Equals(b.Content, "SAVE")));

        saved.ShouldHaveSingleItem().Text.ShouldBe("cet homme");
        dictionary.Entries.ShouldBeEmpty();
    }

    [AvaloniaFact]
    public void An_ordinary_word_is_fixed_here_but_makes_no_rule_unless_ticked()
    {
        var (window, dictionary, saved) = Fix("open the cloud");
        Type(window, "open the Claude");
        var rule = All<CheckBox>(window).ShouldHaveSingleItem();
        rule.IsChecked.ShouldBe(false);

        rule.IsChecked = true;
        Type(window, "now open the Claude");
        All<CheckBox>(window).ShouldHaveSingleItem().IsChecked.ShouldBe(true);
        Click(All<Button>(window).Single(b => Equals(b.Content, "SAVE")));

        saved.Count.ShouldBe(1);
        dictionary.Entries.Count.ShouldBe(1);
    }

    [AvaloniaFact]
    public void Row_buttons_are_told_apart_by_name()
    {
        var store = new TranscriptStore(Temp("jsonl"));
        store.Add(new TranscriptRecord { Text = "one", At = new DateTimeOffset(2026, 1, 2, 3, 4, 0, TimeSpan.Zero) });
        store.Add(new TranscriptRecord { Text = "two", At = new DateTimeOffset(2026, 1, 2, 3, 4, 30, TimeSpan.Zero) });
        var window = new Window
        {
            Width = 900,
            Height = 600,
            Content = new TranscriptionsView(store, dictionary: new DictionaryFile(Temp("txt"))),
        };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        string[] labels = ["COPY", "FIX", "DELETE"];
        var names = All<Button>(window).Where(b => labels.Contains(b.Content)).Select(AutomationProperties.GetName).ToList();
        names.Count.ShouldBe(6);
        names.ShouldBeUnique();
        names.ShouldAllBe(n => n!.Contains("dictation of"));
        window.Close();
    }

    [AvaloniaFact]
    public void A_pair_is_added_replaced_and_deleted()
    {
        List<(string Key, string Value)> pairs = [];
        var editor = PairList.Build(() => pairs, p => pairs = [.. p], "say", "type", multiline: true);
        var window = new Window { Content = editor };
        window.Show();

        void Add(string key, string value)
        {
            var boxes = All<TextBox>(window);
            boxes[0].Text = key;
            boxes[1].Text = value;
            Click(All<Button>(window).Single(b => Equals(b.Content, "ADD")));
        }

        Add("sign", "one");
        Add("", "ignored");
        Add("SIGN", "two\nlines");
        pairs.ShouldBe([("SIGN", "two\nlines")]);

        Click(All<Button>(window).Single(b => Equals(b.Content, "DELETE")));
        pairs.ShouldBeEmpty();
        window.Close();
    }

    [Fact]
    public void Each_phase_is_announced_and_idle_is_silent()
    {
        static string? Say(PillPhase phase) => HudWindow.Announcement(new PillState(phase, 0, default, PillMode.Raw, "gateway down"));
        Say(PillPhase.Recording).ShouldBe("Recording");
        Say(PillPhase.Notice).ShouldBe("gateway down");
        Say(PillPhase.Idle).ShouldBeNull();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Mascots_hold_still_when_Windows_asks(bool reduced)
    {
        MotionPreference.Reduced = reduced;
        try
        {
            var moved = false;
            foreach (var mascot in Mascots.All)
            {
                var face = mascot.Create(Colors.Teal);
                var state = new PillState(PillPhase.Working, 0, default, PillMode.Raw, string.Empty);
                string At(double seconds)
                {
                    face.Update(state, TimeSpan.FromSeconds(seconds));
                    return string.Join(';', face.GetLogicalAndVisual().Select(v => $"{v.RenderTransform?.Value}{v.Opacity:0.00}"));
                }

                moved |= At(0.3) != At(1.1);
            }

            moved.ShouldBe(!reduced);
        }
        finally
        {
            MotionPreference.Reduced = false;
        }
    }

    [Fact]
    public async Task An_import_that_breaks_in_an_unexpected_way_answers_instead_of_throwing()
    {
        var recording = new RecordingTranscription(new Heard("x"), () => [], () => false);
        var answer = await Composition.ImportAsync("x.mp3", new Broken(), recording, new TranscriptStore(Temp("jsonl")));
        answer.ShouldNotBeNull().ShouldContain("Import failed");
        File.ReadAllText(TestLog.Path).ShouldContain("mfplat.dll");
    }

    [AvaloniaFact]
    public async Task The_pill_speaks_once_it_is_on_screen_and_picks_up_the_transparency_switch()
    {
        var injector = new RecordingTextInjector();
        await using var engine = new DictationEngine(
            FakeAudioCapture.Tone(1), new FakeHotkeySource(), new FakeTranscriber("hello"), injector, () => []);
        var settings = new AppSettings(Temp("json"));
        var before = GlassPreference.Read;
        Themes.Apply("glass", null, true);
        try
        {
            GlassPreference.Read = () => false;
            var hud = new HudWindow(engine, settings, () => { }, () => { });
            var spoken = new List<(string? Text, bool Shown)>();
            var line = ((Canvas)((Panel)hud.Content!).Children[1]).Children.OfType<TextBlock>().Single();
            line.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.TextProperty && line.Text is { Length: > 0 }) spoken.Add((line.Text, hud.IsVisible));
            };
            AutomationProperties.GetLiveSetting(line).ShouldBe(AutomationLiveSetting.Assertive);

            // Read by another window first: the pill must still see the change.
            GlassPreference.Read = () => true;
            GlassPreference.Refresh();
            engine.BeginDictation();
            for (var i = 0; i < 100 && spoken.Count == 0; i++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }

            spoken.ShouldNotBeEmpty();
            spoken[0].ShouldBe(("Recording", true));
            var pill = ((Panel)hud.Content!).Children.OfType<GlassPill>().Single();
            ((SolidColorBrush)pill.Background!).Color.A.ShouldBe((byte)255);
            await engine.CancelAsync();
            hud.Close();
        }
        finally
        {
            GlassPreference.Read = before;
            GlassPreference.Opaque = false;
            Themes.Apply(Themes.DefaultId, null, false);
        }
    }

    /// <summary>The second one came while the first was, or had been, on screen: it had no time of its own left.</summary>
    [AvaloniaFact]
    public async Task Each_notice_stays_its_full_time_even_with_the_same_words()
    {
        await using var engine = new DictationEngine(
            FakeAudioCapture.Tone(60), new FakeHotkeySource(), new FakeTranscriber("hello"), new RecordingTextInjector(), () => []);
        var time = new ManualTime();
        var hud = new HudWindow(engine, new AppSettings(Temp("json")), () => { }, () => { }, time);
        var line = ((Canvas)((Panel)hud.Content!).Children[1]).Children.OfType<TextBlock>().Single();

        async Task Until(Func<bool> done)
        {
            for (var i = 0; i < 500 && !done(); i++)
            {
                await Task.Delay(10);
                Dispatcher.UIThread.RunJobs();
            }

            done().ShouldBeTrue();
        }

        async Task Ticks()
        {
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(40);
                Dispatcher.UIThread.RunJobs();
            }
        }

        // A dictation cancelled, twice: no tick in between sees the engine without a notice.
        for (var dictation = 0; dictation < 2; dictation++)
        {
            engine.BeginDictation();
            await Until(() => hud.IsVisible && line.Text == "Recording");
            await engine.CancelAsync();
            await Until(() => line.Text == "Cancelled");
            await Ticks();
            hud.IsVisible.ShouldBeTrue();

            time.Advance(Tokens.Motion.NoticeLinger - TimeSpan.FromSeconds(1));
            if (dictation == 1)
            {
                engine.ReportNotice("Cancelled");
                await Ticks();
                time.Advance(Tokens.Motion.NoticeLinger - TimeSpan.FromSeconds(1));
            }

            await Ticks();
            hud.IsVisible.ShouldBeTrue();
            time.Advance(TimeSpan.FromSeconds(1));
            await Until(() => !hud.IsVisible);
        }

        hud.Close();
    }

    [Theory]
    [InlineData(true, null, "Transcription failed — audio kept, retry it in History")]
    [InlineData(true, "Transcription failed — no answer", "Transcription failed — audio kept, retry it in History")]
    [InlineData(false, null, "Transcription failed — not kept, history is off")]
    [InlineData(false, "Transcription failed — no answer", "Transcription failed — no answer")]
    public async Task A_dictation_that_could_not_be_transcribed_is_always_told(bool keepHistory, string? said, string shown)
    {
        await using var engine = new DictationEngine(
            FakeAudioCapture.Tone(1), new FakeHotkeySource(), new FakeTranscriber("hello"), new RecordingTextInjector(), () => []);
        if (said is not null) engine.ReportNotice(said);
        var folder = Directory.CreateTempSubdirectory().FullName;
        var failed = new FailedDictations(folder, new FakeTranscriber("hello"), () => [], () => false);

        Composition.KeepLostAudio(engine, keepHistory, failed, new FailedDictation(DateTimeOffset.Now, new float[1600]));

        engine.Notice.ShouldBe(shown);
        failed.Count.ShouldBe(keepHistory ? 1 : 0);
    }

    private sealed class Broken : IAudioFileReader
    {
        public float[]? Read(string path, TimeSpan limit) => throw new DllNotFoundException("mfplat.dll");
    }

    private sealed class Reader(float[]? samples) : IAudioFileReader
    {
        public float[]? Read(string path, TimeSpan limit) => samples;
    }

    private sealed class Heard(string? text) : ITranscriber
    {
        public bool IsReady => true;
        public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public ValueTask<string> TranscribeAsync(ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken) =>
            text is null ? throw new TranscriptionFailedException("gateway down") : ValueTask.FromResult(text);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Theory]
    [InlineData(true, true, "cloud code", null)]
    [InlineData(false, true, "never", "Not a readable")]
    [InlineData(true, false, "never", "No speech")]
    [InlineData(true, true, null, "gateway down")]
    public async Task An_import_lands_in_history_or_says_why_not(bool readable, bool speech, string? heard, string? problem)
    {
        var samples = new float[AudioChunk.SampleRate];
        if (speech) Array.Fill(samples, 0.3f);
        var store = new TranscriptStore(Temp("jsonl"));
        var recording = new RecordingTranscription(
            new Heard(heard), () => [DictionaryEntry.Correction("cloud code", "Claude Code")], () => false);

        var answer = await Composition.ImportAsync("x.mp3", new Reader(readable ? samples : null), recording, store);

        if (problem is null)
        {
            answer.ShouldBeNull();
            store.Records.ShouldHaveSingleItem().Text.ShouldBe("Claude Code");
        }
        else
        {
            answer.ShouldNotBeNull().ShouldContain(problem);
            store.Records.ShouldBeEmpty();
        }
    }
}

internal static class VisualTreeForTests
{
    /// <summary>Every control under <paramref name="root"/>, shown or not.</summary>
    public static IEnumerable<Control> GetLogicalAndVisual(this Control root)
    {
        yield return root;
        IEnumerable<Control> children = root switch
        {
            Panel panel => panel.Children,
            Decorator { Child: { } child } => [child],
            ContentControl { Content: Control content } => [content],
            Viewbox { Child: { } boxed } => [boxed],
            _ => [],
        };
        foreach (var child in children)
        {
            foreach (var nested in child.GetLogicalAndVisual()) yield return nested;
        }
    }
}
