using System.Runtime.CompilerServices;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// The sounds mark the start and end of recording and never cost a dictation anything. What
/// a real speaker and microphone do with them is a hand check: see AGENTS.md.
/// </summary>
public sealed class DictationCuesTests
{
    private static readonly byte[] Rising = WavTempo.RisingCue(50);
    private static readonly byte[] Falling = WavTempo.FallingCue(50);

    /// <summary>A clip lasts until <see cref="Hold"/> completes; instant when there is none.</summary>
    private sealed class FakePlayer : IAudioPlayer
    {
        private readonly Lock _lock = new();
        private readonly List<byte[]> _started = [];

        public TaskCompletionSource? Hold { get; set; }

        public Func<Task>? Fail { get; set; }

        public List<byte[]> Started
        {
            get
            {
                lock (_lock) return [.. _started];
            }
        }

        public Task PlayAsync(byte[] wav, CancellationToken cancellationToken)
        {
            lock (_lock) _started.Add(wav);
            return Fail?.Invoke() ?? Hold?.Task ?? Task.CompletedTask;
        }
    }

    /// <summary>Delivers one chunk of speech, then records until cancelled; can fail on demand.</summary>
    private sealed class OneChunkCapture : IAudioCapture
    {
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Delivered { get; private set; }

        public void Fail() => _end.SetException(new InvalidOperationException("device gone"));

        public bool IsCapturing => false;

        public async IAsyncEnumerable<AudioChunk> CaptureAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            var tone = new float[AudioChunk.SampleRate];
            for (var i = 0; i < tone.Length; i++) tone[i] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / AudioChunk.SampleRate);
            yield return new AudioChunk(tone);
            Delivered = true;
            await _end.Task.WaitAsync(cancellationToken);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    /// <summary>A transcription that lasts until the test lets it finish.</summary>
    private sealed class HeldTranscriber : ITranscriber
    {
        public TaskCompletionSource<string> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsReady => true;

        public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public async ValueTask<string> TranscribeAsync(
            ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken) =>
            await Result.Task;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Rig
    {
        public FakePlayer Player { get; } = new();
        public OneChunkCapture Capture { get; } = new();
        public FakeHotkeySource Hotkey { get; } = new();
        public FakeHotkeySource Cancel { get; } = new();
        public RecordingTextInjector Injector { get; } = new();
        public bool Enabled { get; set; } = true;
        public int Volume { get; set; } = 50;
        public List<string> Reports { get; } = [];
        public DictationEngine Engine { get; }

        public Rig(ITranscriber? transcriber = null, Action<string>? report = null)
        {
            var cues = new DictationCues(Player, () => Enabled, () => Volume, report ?? (m => { lock (Reports) Reports.Add(m); }));
            Engine = new DictationEngine(
                Capture, Hotkey, transcriber ?? new FakeTranscriber("bonjour"), Injector, () => [], new FakeClock(),
                cancelHotkey: Cancel, cues: cues);
        }

        public async Task DictateAsync()
        {
            var typed = Injector.Injected.Count;
            await RecordAsync();
            Hotkey.Release();
            await UntilAsync(() => Injector.Injected.Count > typed && Engine.State == DictationState.Idle);
        }

        public async Task RecordAsync()
        {
            Hotkey.Press();
            await UntilAsync(() => Capture.Delivered);
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000 && !condition(); i++) await Task.Delay(1);
        condition().ShouldBeTrue();
    }

    [Fact]
    public async Task A_dictation_rises_at_the_press_and_falls_at_the_release()
    {
        var rig = new Rig();

        await rig.RecordAsync();
        await UntilAsync(() => rig.Player.Started.Count == 1);
        rig.Player.Started.ShouldBe([Rising]);

        rig.Hotkey.Release();
        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Fact]
    public async Task Off_plays_nothing_and_the_setting_applies_at_the_next_press()
    {
        var rig = new Rig { Enabled = false };

        await rig.DictateAsync();
        rig.Enabled = true;
        await rig.DictateAsync();

        // Anything the first dictation had queued would play before these, on the same chain.
        await UntilAsync(() => rig.Player.Started.Count >= 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Fact]
    public async Task A_quick_tap_holds_the_stop_cue_until_the_start_cue_has_ended()
    {
        var rig = new Rig();
        rig.Player.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        rig.Hotkey.Press();
        rig.Hotkey.Release();
        await UntilAsync(() => rig.Player.Started.Count == 1);
        await UntilAsync(() => rig.Engine.State == DictationState.Idle);
        await Task.Delay(30);
        rig.Player.Started.ShouldBe([Rising]);

        rig.Player.Hold.SetResult();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Fact]
    public async Task A_stuck_sound_device_does_not_hold_up_the_dictation()
    {
        var rig = new Rig();
        rig.Player.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await rig.DictateAsync();

        rig.Injector.Injected.ShouldBe(["bonjour"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failing_sound_device_is_reported_and_the_dictation_still_types(bool thrown)
    {
        var rig = new Rig();
        rig.Player.Fail = () => thrown
            ? throw new IOException("no device")
            : Task.FromException(new IOException("no device"));

        await rig.DictateAsync();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        await UntilAsync(() => { lock (rig.Reports) return rig.Reports.Count == 2; });
        rig.Injector.Injected.ShouldBe(["bonjour"]);
        rig.Reports.ShouldAllBe(m => m.Contains("no device"));
    }

    [Fact]
    public async Task A_report_that_throws_does_not_stop_the_next_cue()
    {
        var rig = new Rig(report: _ => throw new InvalidOperationException("log is gone"));
        rig.Player.Fail = () => throw new IOException("no device");

        await rig.DictateAsync();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Fact]
    public async Task A_press_that_starts_no_recording_plays_nothing()
    {
        var transcriber = new HeldTranscriber();
        var rig = new Rig(transcriber);
        await rig.RecordAsync();
        rig.Hotkey.Release();
        await UntilAsync(() => rig.Engine.State == DictationState.Transcribing);

        rig.Hotkey.Press();
        rig.Hotkey.Release();
        transcriber.Result.SetResult("bonjour");

        await UntilAsync(() => rig.Engine.State == DictationState.Idle);
        await UntilAsync(() => rig.Player.Started.Count >= 2);
        await Task.Delay(30);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 0)]
    public async Task A_change_mid_dictation_never_leaves_half_a_pair(bool enabledAtPress, int cues)
    {
        var rig = new Rig { Enabled = enabledAtPress };

        await rig.RecordAsync();
        rig.Enabled = !enabledAtPress;
        rig.Hotkey.Release();
        await UntilAsync(() => rig.Engine.State == DictationState.Idle);

        await UntilAsync(() => rig.Player.Started.Count >= cues);
        await Task.Delay(30);
        rig.Player.Started.Count.ShouldBe(cues);
    }

    [Fact]
    public async Task A_failed_capture_stays_silent_until_the_release_plays_the_falling_cue()
    {
        var rig = new Rig();
        await rig.RecordAsync();

        rig.Capture.Fail();
        await UntilAsync(() => rig.Engine.Level == 0);
        await Task.Delay(30);
        rig.Engine.State.ShouldBe(DictationState.Recording);
        rig.Player.Started.ShouldBe([Rising]);

        rig.Hotkey.Release();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }

    [Fact]
    public async Task Each_cue_plays_at_the_volume_set_when_it_plays()
    {
        var rig = new Rig();

        await rig.RecordAsync();
        await UntilAsync(() => rig.Player.Started.Count == 1);
        rig.Volume = 100;
        rig.Hotkey.Release();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, WavTempo.FallingCue(100)]);
    }

    [Fact]
    public async Task Escape_ends_the_recording_with_the_falling_cue()
    {
        var rig = new Rig();

        await rig.RecordAsync();
        rig.Cancel.Press();

        await UntilAsync(() => rig.Player.Started.Count == 2);
        rig.Player.Started.ShouldBe([Rising, Falling]);
    }
}
