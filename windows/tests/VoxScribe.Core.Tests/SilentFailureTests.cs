using System.Runtime.CompilerServices;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>What goes wrong around a dictation is told, and never costs the text.</summary>
public sealed class SilentFailureTests
{
    /// <summary>A microphone that fails after some chunks of speech, or at once.</summary>
    private sealed class BrokenCapture(int chunks, float level = 0.5f) : IAudioCapture
    {
        public bool IsCapturing => false;

        public async IAsyncEnumerable<AudioChunk> CaptureAsync([EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            var tone = new float[AudioChunk.SampleRate];
            for (var i = 0; i < tone.Length; i++) tone[i] = level * MathF.Sin(2 * MathF.PI * 440 * i / AudioChunk.SampleRate);
            for (var i = 0; i < chunks; i++) yield return new AudioChunk(tone);
            throw new InvalidOperationException("device gone");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 3000 && !done(); i++) await Task.Delay(1);
    }

    /// <summary>What was heard before the failure is still typed at release.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_microphone_that_fails_says_why(int heard)
    {
        var key = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = new DictationEngine(
            new BrokenCapture(heard), key, new FakeTranscriber("Bonjour."), injector, () => [], new FakeClock());

        key.Press();
        await Until(() => engine.Notice.Length > 0);
        key.Release();
        await Until(() => engine.State == DictationState.Idle);

        engine.State.ShouldBe(DictationState.Idle);
        engine.Notice.ShouldStartWith(heard == 0 ? "The microphone did not open" : "The microphone stopped");
        engine.Notice.ShouldContain("device gone");
        injector.Injected.ShouldBe(heard == 0 ? [] : ["Bonjour."]);
    }

    /// <summary>No second press comes: the user would talk to a dead microphone.</summary>
    [Fact]
    public async Task A_microphone_that_fails_ends_a_toggle_dictation()
    {
        var key = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = new DictationEngine(
            new BrokenCapture(1), key, new FakeTranscriber("Bonjour."), injector, () => [], new FakeClock())
        { ToggleMode = true };

        key.Press();
        await Until(() => injector.Injected.Count > 0 && engine.State == DictationState.Idle);

        engine.State.ShouldBe(DictationState.Idle);
        engine.Notice.ShouldStartWith("The microphone stopped");
        injector.Injected.ShouldBe(["Bonjour."]);
    }

    /// <summary>From the band or --dictate: nobody holds a key, even when the dictation before had one.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_microphone_that_fails_ends_a_dictation_started_without_a_key(bool command)
    {
        var key = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        await using var engine = new DictationEngine(
            new BrokenCapture(1), key, new FakeTranscriber("Bonjour."), injector, () => [], new FakeClock());
        key.Press();
        key.Release();
        await Until(() => injector.Injected.Count > 0 && engine.State == DictationState.Idle);

        var notices = engine.NoticeCount;
        if (command) engine.BeginCommand();
        else engine.BeginDictation();
        await Until(() => engine.NoticeCount > notices && engine.State == DictationState.Idle);

        engine.State.ShouldBe(DictationState.Idle);
        engine.NoticeCount.ShouldBeGreaterThan(notices);
    }

    [Fact]
    public async Task A_microphone_that_fails_on_quiet_audio_still_says_why()
    {
        var key = new FakeHotkeySource();
        await using var engine = new DictationEngine(
            new BrokenCapture(3, level: 0.0001f), key, new FakeTranscriber("Bonjour."), new RecordingTextInjector(), () => [], new FakeClock());

        key.Press();
        await Until(() => engine.Notice.Length > 0);
        key.Release();
        await Until(() => engine.State == DictationState.Idle);

        engine.Notice.ShouldStartWith("The microphone stopped");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_history_that_cannot_be_saved_does_not_stop_the_text(bool editing)
    {
        var microphone = FakeAudioCapture.Tone(1.0);
        var plain = new FakeHotkeySource();
        var edit = new FakeHotkeySource();
        var injector = new RecordingTextInjector { Selection = "le texte" };
        await using var engine = new DictationEngine(
            microphone, plain, new FakeTranscriber("Bonjour."), injector, () => [], new FakeClock(), editHotkey: edit)
        {
            Edit = (_, _, _) => Task.FromResult(new EditOutcome("Bonjour.", null)),
        };
        engine.Completed += (_, _) => throw new IOException("disk full");

        var key = editing ? edit : plain;
        key.Press();
        await microphone.Played.WaitAsync(TimeSpan.FromSeconds(30));
        key.Release();
        await Until(() => engine.State == DictationState.Idle);

        injector.Injected.ShouldBe(["Bonjour."]);
        engine.Notice.ShouldBe("Not saved in History — disk full");
    }

    /// <summary>A command that went nowhere is the worse news, so it stays on screen.</summary>
    [Fact]
    public async Task A_text_that_was_not_sent_is_told_before_the_history()
    {
        var microphone = FakeAudioCapture.Tone(1.0);
        var command = new FakeHotkeySource();
        await using var engine = new DictationEngine(
            microphone, new FakeHotkeySource(), new FakeTranscriber("Bonjour."), new RecordingTextInjector(),
            () => [], new FakeClock(), commandHotkey: command);
        engine.Completed += (_, _) => throw new IOException("disk full");

        command.Press();
        await microphone.Played.WaitAsync(TimeSpan.FromSeconds(30));
        command.Release();
        await Until(() => engine.State == DictationState.Idle);

        engine.Notice.ShouldContain("command not sent");
    }
}
