using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>A transcriber that fails must never cost the user what they said.</summary>
public sealed class FailedDictationsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("vox-failed-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>Answers from a script; a null answer is a failure.</summary>
    private sealed class ScriptedTranscriber(params string?[] answers) : ITranscriber
    {
        private int _next;

        public int Calls => _next;

        public Action? Asked { get; init; }

        public bool IsReady => true;

        public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public ValueTask<string> TranscribeAsync(
            ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken)
        {
            Asked?.Invoke();
            var answer = answers[Math.Min(_next++, answers.Length - 1)];
            return answer is null ? throw new TranscriptionFailedException("gateway answered 500") : ValueTask.FromResult(answer);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private static float[] Tone(double seconds) =>
        [.. Enumerable.Range(0, (int)(seconds * AudioChunk.SampleRate)).Select(i => 0.5f * MathF.Sin(i / 6f))];

    private FailedDictations Kept(ITranscriber transcriber, params DictionaryEntry[] dictionary) =>
        new(_folder, transcriber, () => dictionary, () => false);

    private static async Task<(RecordingTextInjector Injector, List<FailedDictation> Failed)> DictateAsync(
        ITranscriber transcriber, bool cancel = false)
    {
        var hotkey = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        var failed = new List<FailedDictation>();
        var capture = FakeAudioCapture.Phrases(3);
        await using var engine = new DictationEngine(
            capture, hotkey, transcriber, injector, () => [], new FakeClock());
        engine.Failed += (_, f) => failed.Add(f);

        hotkey.Press();
        for (var i = 0; i < 2000 && !capture.IsCapturing; i++) await Task.Delay(1);
        for (var i = 0; i < 2000 && capture.IsCapturing; i++) await Task.Delay(1);
        if (cancel) await engine.CancelAsync();
        else hotkey.Release();
        for (var i = 0; i < 500 && engine.State != DictationState.Idle; i++) await Task.Delay(1);
        return (injector, failed);
    }

    [Fact]
    public async Task A_lost_phrase_keeps_the_whole_audio_and_still_types_the_others()
    {
        var (injector, failed) = await DictateAsync(new ScriptedTranscriber("one", null, "three"));

        injector.Injected.ShouldBe(["one three"]);
        var kept = failed.ShouldHaveSingleItem();
        ((double)kept.Samples.Length / AudioChunk.SampleRate).ShouldBeGreaterThan(5.9);
    }

    [Fact]
    public async Task A_clean_dictation_and_a_cancelled_one_keep_no_audio()
    {
        (await DictateAsync(new ScriptedTranscriber("fine"))).Failed.ShouldBeEmpty();
        (await DictateAsync(new ScriptedTranscriber((string?)null), cancel: true)).Failed.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_retry_gives_the_corrected_text_and_removes_the_audio_after_a_restart()
    {
        var at = DateTimeOffset.FromUnixTimeMilliseconds(1_790_000_000_123);
        Kept(new ScriptedTranscriber((string?)null)).Add(new FailedDictation(at, Tone(2))).ShouldBeTrue();

        var reopened = Kept(new ScriptedTranscriber("open get hub"), DictionaryEntry.Correction("get hub", "GitHub"));
        reopened.Count.ShouldBe(1);
        var saved = new List<TranscriptRecord>();
        (await reopened.RetryAsync(saved.Add, CancellationToken.None)).ShouldBe(1);

        var record = saved.ShouldHaveSingleItem();
        record.Text.ShouldBe("open GitHub");
        record.At.ShouldBe(at);
        record.AudioSeconds.ShouldBe(2, 0.01);
        reopened.Count.ShouldBe(0);
    }

    /// <summary>As while dictating: dictionary, spoken punctuation, one space between phrases and none after a new line.</summary>
    [Fact]
    public async Task A_long_recording_is_corrected_and_joined_like_a_dictation()
    {
        var recording = new RecordingTranscription(
            new ScriptedTranscriber(" first à la ligne ", "", "cloud code virgule second", "third"),
            () => [DictionaryEntry.Correction("cloud code", "Claude Code")], () => true);

        var record = await recording.TranscribeAsync(DateTimeOffset.UnixEpoch, Tone(200), CancellationToken.None);

        record.ShouldNotBeNull().Text.ShouldBe("first\nClaude Code, second third");
        record.Corrections.ShouldHaveSingleItem().To.ShouldBe("Claude Code");
    }

    /// <summary>An import or a retry in the first seconds after start.</summary>
    [Fact]
    public async Task A_recording_waits_for_the_model_to_load()
    {
        var loaded = new TaskCompletionSource();
        var recording = new RecordingTranscription(
            new ScriptedTranscriber("hello") { Asked = () => loaded.Task.IsCompleted.ShouldBeTrue() }, () => [], () => false, () => loaded.Task);

        var record = recording.TranscribeAsync(DateTimeOffset.UnixEpoch, Tone(1), CancellationToken.None);
        record.IsCompleted.ShouldBeFalse();
        loaded.SetResult();

        (await record).ShouldNotBeNull().Text.ShouldBe("hello");
    }

    [Fact]
    public async Task A_retry_that_fails_again_keeps_the_audio()
    {
        var kept = Kept(new ScriptedTranscriber((string?)null));
        kept.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), Tone(1)));

        (await kept.RetryAsync(_ => { }, CancellationToken.None)).ShouldBe(0);
        kept.Count.ShouldBe(1);
    }

    [Fact]
    public async Task Discarding_during_a_retry_holds()
    {
        FailedDictations? kept = null;
        kept = Kept(new ScriptedTranscriber("back again") { Asked = () => kept!.Clear() });
        kept.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), Tone(1)));

        var saved = new List<TranscriptRecord>();
        (await kept.RetryAsync(saved.Add, CancellationToken.None)).ShouldBe(0);
        saved.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_refused_recording_does_not_block_the_rest_but_a_dead_gateway_stops_the_retry()
    {
        FailedDictations Three(ITranscriber t)
        {
            var kept = Kept(t);
            for (var i = 1; i <= 3; i++) kept.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(i), Tone(1)));
            return kept;
        }

        var dead = new ScriptedTranscriber((string?)null);
        await Three(dead).RetryAsync(_ => { }, CancellationToken.None);
        dead.Calls.ShouldBe(2);

        (await Three(new ScriptedTranscriber(null, "two", "three")).RetryAsync(_ => { }, CancellationToken.None)).ShouldBe(2);
    }

    [Fact]
    public async Task A_corrupt_file_does_not_block_the_others()
    {
        File.WriteAllText(Path.Combine(_folder, "1.wav"), "not audio");
        var kept = Kept(new ScriptedTranscriber("recovered"));
        kept.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddDays(1), Tone(1)));

        (await kept.RetryAsync(_ => { }, CancellationToken.None)).ShouldBe(1);
        kept.Count.ShouldBe(1);
    }

    [Fact]
    public void Only_the_newest_are_kept_and_clear_removes_them_all()
    {
        var kept = Kept(new ScriptedTranscriber("x"));
        for (var i = 1; i <= FailedDictations.Limit + 3; i++)
            kept.Add(new FailedDictation(DateTimeOffset.UnixEpoch.AddHours(i), Tone(0.1)));

        kept.Count.ShouldBe(FailedDictations.Limit);
        File.Exists(Path.Combine(_folder, $"{DateTimeOffset.UnixEpoch.AddHours(1).ToUnixTimeMilliseconds()}.wav")).ShouldBeFalse();

        kept.Clear();
        kept.Count.ShouldBe(0);
    }

    [Fact]
    public void Records_read_before_a_change_do_not_move_under_the_reader()
    {
        var store = new TranscriptStore(Path.Combine(_folder, "transcripts.jsonl"));
        store.Add(new TranscriptRecord { Text = "first" });
        var seen = store.Records;

        // The engine adds from its worker thread while a view enumerates on the UI thread.
        Should.NotThrow(() => { foreach (var _ in seen) store.Add(new TranscriptRecord { Text = "second" }); });
        seen.Count.ShouldBe(1);
        store.Records.Count.ShouldBe(2);
    }
}
