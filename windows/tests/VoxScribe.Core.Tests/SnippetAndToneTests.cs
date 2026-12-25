using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class SnippetAndToneTests
{
    private static readonly Snippet[] Stored = [new("ma signature", "Cordialement,\nG."), new("revue l'équipe", "Fais une revue.")];

    [Theory]
    [InlineData("Ma signature.", "Cordialement,\nG.")]
    [InlineData("  ma   signature !", "Cordialement,\nG.")]
    [InlineData("Revue l’équipe", "Fais une revue.")]
    [InlineData("mets ma signature ici", null)]
    [InlineData("signature", null)]
    [InlineData("...", null)]
    public void Only_a_whole_dictation_expands(string spoken, string? expected) =>
        Snippets.Expand(Stored, spoken).ShouldBe(expected);

    [Fact]
    public void A_snippet_without_a_phrase_never_matches() =>
        Snippets.Expand([new Snippet("", "boom"), new Snippet("!", "boom")], "?").ShouldBeNull();

    [Theory]
    [InlineData("general - SLACK", "casual")]
    [InlineData("Inbox - Outlook", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_first_matching_window_gives_the_tone(string? title, string? expected) =>
        AppTones.For([new("", "never"), new("slack", "casual"), new("general", "other")], title).ShouldBe(expected);

    [Fact]
    public void A_tone_is_added_to_the_prompt_and_no_tone_leaves_it_alone()
    {
        TextCleaner.PromptFor("no final full stop").ShouldEndWith("no final full stop");
        TextCleaner.PromptFor("no final full stop").ShouldStartWith(TextCleaner.PromptFor(null));
        TextCleaner.PromptFor("  ").ShouldBe(TextCleaner.PromptFor(null));
    }

    private static async Task<DictationEngine> DictateAsync(
        string heard, RecordingTextInjector injector, Action<DictationEngine>? configure = null,
        IAudioCapture? capture = null, bool cleanup = false)
    {
        var plain = new FakeHotkeySource();
        var clean = new FakeHotkeySource();
        var engine = new DictationEngine(
            capture ?? FakeAudioCapture.Tone(2.0), plain, new FakeTranscriber(heard), injector, () => [], new FakeClock(),
            cleanupHotkey: clean)
        {
            ExpandSnippet = spoken => Snippets.Expand(Stored, spoken),
        };
        configure?.Invoke(engine);

        var key = cleanup ? clean : plain;
        key.Press();
        for (var i = 0; i < 300 && engine.State != DictationState.Recording; i++) await Task.Delay(1);
        for (var i = 0; i < 300 && engine.Level == 0; i++) await Task.Delay(1);
        await Task.Delay(20);
        key.Release();
        for (var i = 0; i < 300 && engine.State != DictationState.Idle; i++) await Task.Delay(1);
        return engine;
    }

    [Fact]
    public async Task A_snippet_is_typed_as_stored_and_never_cleaned()
    {
        var injector = new RecordingTextInjector();
        var cleaned = false;
        await using var engine = await DictateAsync("Ma signature.", injector, e => e.Cleanup = (text, _) =>
        {
            cleaned = true;
            return Task.FromResult(new CleanupOutcome("cleaned " + text, true));
        }, cleanup: true);

        injector.Injected.ShouldBe(["Cordialement,\nG."]);
        cleaned.ShouldBeFalse();
        engine.Journal.InjectedText.ShouldBe("Cordialement,\nG.");
    }

    [Fact]
    public async Task While_typing_as_you_speak_the_phrase_is_replaced_by_its_block()
    {
        var injector = new RecordingTextInjector();
        await using var engine = await DictateAsync("Ma signature.", injector, e => e.IncrementalInjection = true);

        injector.Injected.ShouldBe(["Ma signature.", "Cordialement,\nG."]);
        injector.Backspaces.ShouldBe("Ma signature.".Length);
        engine.Journal.InjectedText.ShouldBe("Cordialement,\nG.");
    }

    [Fact]
    public async Task The_window_is_read_when_the_utterance_begins()
    {
        var title = "Slack";
        await using var engine = await DictateAsync("hello", new RecordingTextInjector(), e => e.ForegroundTitle = () =>
        {
            var now = title;
            title = "Word";
            return now;
        });

        engine.WindowTitle.ShouldBe("Slack");
    }

    [Theory]
    [InlineData(2.0, true)]
    [InlineData(0.5, false)]
    public async Task A_microphone_too_quiet_to_hear_is_reported_and_a_short_tap_is_not(double seconds, bool reported)
    {
        await using var engine = await DictateAsync("never asked", new RecordingTextInjector(), capture: new Whisper(seconds));
        engine.Notice.Contains("Heard nothing from Headset", StringComparison.Ordinal).ShouldBe(reported);
    }

    /// <summary>Room noise far under the speech floor, but not digital silence.</summary>
    private sealed class Whisper(double seconds) : IAudioCapture
    {
        public bool IsCapturing => false;

        public string? DeviceName => "Headset";

        public async IAsyncEnumerable<AudioChunk> CaptureAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var block = new float[AudioChunk.SampleRate / 10];
            Array.Fill(block, StreamingSegmenter.SilenceFloor / 10);
            for (var i = 0; i < seconds * 10; i++) yield return new AudioChunk(block);
            await Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
