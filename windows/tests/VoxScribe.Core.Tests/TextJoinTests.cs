using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>A dictation continues the text already in front of the caret.</summary>
public sealed class TextJoinTests
{
    [Theory]
    [InlineData("On se voit jeudi.", "Le build passe.", " Le build passe.")]
    [InlineData("version 2", "Ensuite", " Ensuite")]
    [InlineData("(voir plus bas)", "Ensuite", " Ensuite")]
    public void A_space_goes_after_a_word_or_a_closing_mark(string before, string text, string typed) =>
        TextJoin.After(before, text).ShouldBe(typed);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("fin de phrase. ")]
    [InlineData("ligne\n")]
    [InlineData("l'")]
    [InlineData("(")]
    [InlineData("C:\\Users\\")]
    [InlineData("\uFFFC")]
    public void Nothing_is_added_where_no_space_belongs(string? before) =>
        TextJoin.After(before, "Bonjour").ShouldBe("Bonjour");

    [Theory]
    [InlineData(", et voilà")]
    [InlineData("\nsuite")]
    [InlineData(" déjà espacé")]
    public void Text_that_brings_its_own_start_gets_no_space(string text) =>
        TextJoin.After("mot", text).ShouldBe(text);

    [Theory]
    [InlineData("je pense que", "Le build passe.", " le build passe.")]
    [InlineData("il est tard,", "Mais on continue", " mais on continue")]
    [InlineData("je pense que ", "Le build passe.", "le build passe.")]
    public void A_common_opening_word_loses_its_capital_mid_sentence(string before, string text, string typed) =>
        TextJoin.After(before, text).ShouldBe(typed);

    [Theory]
    [InlineData("je pense que", "Paul arrive", " Paul arrive")]
    [InlineData("and then", "I left", " I left")]
    [InlineData("C'est fini.", "Le reste suit", " Le reste suit")]
    public void Names_and_new_sentences_keep_their_capital(string before, string text, string typed) =>
        TextJoin.After(before, text).ShouldBe(typed);

    [Fact]
    public void A_stored_block_gains_a_space_but_keeps_its_capital() =>
        TextJoin.After("signé", "Le Comité", verbatim: true).ShouldBe(" Le Comité");

    private static async Task DictateAsync(FakeHotkeySource hotkey, DictationEngine engine)
    {
        hotkey.Press();
        for (var i = 0; i < 300 && engine.State != DictationState.Recording; i++) await Task.Delay(1);
        for (var i = 0; i < 300 && engine.Level == 0; i++) await Task.Delay(1);
        hotkey.Release();
        for (var i = 0; i < 300 && engine.State != DictationState.Idle; i++) await Task.Delay(1);
    }

    private static DictationEngine Build(
        FakeHotkeySource hotkey, RecordingTextInjector injector, FakeInsertionPoint point, bool incremental = false) =>
        new(FakeAudioCapture.Tone(1.0), hotkey, new FakeTranscriber("Bonjour."), injector, () => [], new FakeClock())
        {
            InsertionPoint = point,
            SmartJoin = true,
            IncrementalInjection = incremental,
        };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_text_before_the_caret_decides_and_undo_takes_the_space_back(bool incremental)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, "Salut.", false)), incremental);

        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe([" Bonjour."]);

        (await engine.UndoLastDictationAsync(CancellationToken.None)).ShouldBeTrue();
        injector.Backspaces.ShouldBe(" Bonjour.".Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_with_more_rights_is_reported(bool elevated)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, null, elevated)));

        await DictateAsync(hotkey, engine);
        engine.Notice.Contains("administrator", StringComparison.Ordinal).ShouldBe(elevated);
        injector.Injected.ShouldBe(["Bonjour."]);
    }

    [Fact]
    public async Task Off_leaves_the_text_as_it_was()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        var point = new FakeInsertionPoint(new(1, "Salut.", false));
        await using var engine = Build(hotkey, injector, point);
        engine.SmartJoin = false;

        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour."]);
        point.TextReads.ShouldBe(0);
    }

    [Fact]
    public async Task A_window_that_hides_its_text_is_joined_to_the_last_dictation_typed_there()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, null, false)));

        await DictateAsync(hotkey, engine);
        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour.", " Bonjour."]);
    }

    [Fact]
    public async Task A_key_pressed_while_the_text_is_being_pasted_counts()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, null, false)));
        injector.Injecting = () => engine.KeyTyped(0x0D);

        await DictateAsync(hotkey, engine);
        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour.", "Bonjour."]);
    }

    [Fact]
    public async Task A_snippet_typed_in_mid_sentence_keeps_its_capital()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, "signé", false)));
        engine.ExpandSnippet = _ => "Le Comité";

        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe([" Le Comité"]);
    }

    [Fact]
    public async Task A_snippet_replacing_its_phrase_keeps_the_space_where_the_text_is_hidden()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, null, false)), incremental: true);

        await DictateAsync(hotkey, engine);
        engine.ExpandSnippet = _ => "Bloc";
        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour.", " Bonjour.", " Bloc"]);
    }

    [Fact]
    public async Task A_snippet_replacing_its_phrase_follows_what_stood_before_the_phrase()
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        var point = new FakeInsertionPoint(new(1, "mot ", false));
        await using var engine = Build(hotkey, injector, point, incremental: true);
        engine.ExpandSnippet = _ => "Bloc";
        // The app has not processed the backspaces yet: a second reading would see the phrase.
        injector.Injecting = () => point.Current = new(1, "mot Bonjour.", false);

        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour.", "Bloc"]);
    }

    [Theory]
    [InlineData(0xA0)]   // left Shift, half of the cleanup shortcut
    [InlineData(0x11)]   // Ctrl
    [InlineData(0xAF)]   // volume up
    [InlineData(0x78)]   // F9
    public async Task A_key_that_moves_no_caret_changes_nothing(int key)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = Build(hotkey, injector, new FakeInsertionPoint(new(1, null, false)));

        await DictateAsync(hotkey, engine);
        engine.KeyTyped(key);
        await DictateAsync(hotkey, engine);
        injector.Injected.ShouldBe(["Bonjour.", " Bonjour."]);
    }

    [Theory]
    [InlineData("key")]
    [InlineData("window")]
    [InlineData("undo")]
    public async Task The_last_dictation_is_forgotten_after(string what)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        var point = new FakeInsertionPoint(new(1, null, false));
        await using var engine = Build(hotkey, injector, point);

        await DictateAsync(hotkey, engine);
        if (what == "key") engine.KeyTyped(0x0D);
        if (what == "window") point.Current = new(2, null, false);
        if (what == "undo") await engine.UndoLastDictationAsync(CancellationToken.None);
        await DictateAsync(hotkey, engine);

        injector.Injected.ShouldBe(["Bonjour.", "Bonjour."]);
    }
}
