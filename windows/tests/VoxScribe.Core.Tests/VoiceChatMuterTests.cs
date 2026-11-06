using System.Runtime.CompilerServices;
using Shouldly;
using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// A held key mutes the voice chat for exactly as long as the microphone records. The real
/// key, and Discord's reaction to it, are a hand check: see AGENTS.md.
/// </summary>
public sealed class VoiceChatMuterTests
{
    private const int F24 = 0x87;

    private static readonly (int, bool) Down = (F24, true);
    private static readonly (int, bool) Up = (F24, false);

    /// <summary>Records until cancelled, as a microphone does; can fail on demand.</summary>
    private sealed class HeldCapture : IAudioCapture
    {
        private readonly TaskCompletionSource _end = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool IsCapturing { get; private set; }

        public int Starts { get; private set; }

        /// <summary>When set, the next stop lingers until this completes, as a slow driver can.</summary>
        public TaskCompletionSource? Linger { get; set; }

        public void Fail() => _end.SetException(new InvalidOperationException("device gone"));

        public void EndQuietly() => _end.SetResult();

        public async IAsyncEnumerable<AudioChunk> CaptureAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            IsCapturing = true;
            Starts++;
            try
            {
                var tone = new float[AudioChunk.SampleRate];
                for (var i = 0; i < tone.Length; i++) tone[i] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / AudioChunk.SampleRate);
                yield return new AudioChunk(tone);
                await _end.Task.WaitAsync(cancellationToken);
            }
            finally
            {
                IsCapturing = false;
                if (Linger is { } linger)
                {
                    Linger = null;
                    await linger.Task;
                }
            }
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
        public RecordingKeySender Keys { get; } = new();
        public HeldCapture Capture { get; } = new();
        public FakeHotkeySource Hotkey { get; } = new();
        public FakeHotkeySource Cleanup { get; } = new();
        public FakeHotkeySource Command { get; } = new();
        public FakeHotkeySource Cancel { get; } = new();
        public RecordingTextInjector Injector { get; } = new();
        public bool Enabled { get; set; } = true;
        public DictationEngine Engine { get; }

        public Rig(ITranscriber? transcriber = null, IAudioCapture? capture = null, Action<string>? report = null)
        {
            DictationEngine? engine = null;
            var muter = new VoiceChatMuter(Keys, () => Enabled, report ?? (m => engine?.ReportNotice(m)));
            Engine = engine = new DictationEngine(
                capture ?? Capture, Hotkey, transcriber ?? new FakeTranscriber("bonjour"), Injector, () => [], new FakeClock(),
                cleanupHotkey: Cleanup, cancelHotkey: Cancel, commandHotkey: Command, voiceChat: muter);
        }

        public Task RecordingAsync() => UntilAsync(() => Capture.IsCapturing);

        public Task IdleAsync() => UntilAsync(() => Engine.State == DictationState.Idle);

        public Task SentAsync(int count) => UntilAsync(() => Keys.Sent.Count >= count);
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(1);
        condition().ShouldBeTrue();
    }

    private static List<(int, bool)> Sent(Rig rig) => [.. rig.Keys.Sent];

    [Fact]
    public async Task The_microphone_stays_closed_until_the_key_has_gone_down()
    {
        var rig = new Rig();
        using var slow = new ManualResetEventSlim();
        rig.Keys.Hold = slow;

        rig.Hotkey.Press();
        await UntilAsync(() => rig.Keys.Attempts == 1);
        await Task.Delay(30);
        rig.Capture.Starts.ShouldBe(0);

        slow.Set();
        await rig.RecordingAsync();
        Sent(rig).ShouldBe([Down]);
    }

    [Fact]
    public void The_state_machine_does_not_wait_for_the_key()
    {
        var rig = new Rig();
        using var slow = new ManualResetEventSlim();
        rig.Keys.Hold = slow;

        rig.Hotkey.Press();

        // Synchronously, inside the hook's callback: two chords can fire for one gesture.
        rig.Engine.State.ShouldBe(DictationState.Recording);
        slow.Set();
    }

    [Fact]
    public async Task Release_lifts_the_key_while_transcription_still_runs()
    {
        var transcriber = new HeldTranscriber();
        var rig = new Rig(transcriber);

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await rig.SentAsync(2);

        rig.Engine.State.ShouldBe(DictationState.Transcribing);
        Sent(rig).ShouldBe([Down, Up]);

        transcriber.Result.SetResult("bonjour");
        await rig.IdleAsync();
        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task Toggle_mode_holds_the_key_from_the_first_press_to_the_second()
    {
        var rig = new Rig();
        rig.Engine.ToggleMode = true;

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await Task.Delay(20);
        Sent(rig).ShouldBe([Down]);

        rig.Hotkey.Press();
        await rig.IdleAsync();
        await rig.SentAsync(2);
        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task Auto_stop_lifts_the_key()
    {
        var tone = new float[AudioChunk.SampleRate * 2];
        for (var i = 0; i < AudioChunk.SampleRate; i++) tone[i] = 0.5f * MathF.Sin(2 * MathF.PI * 440 * i / AudioChunk.SampleRate);
        var rig = new Rig(capture: new FakeAudioCapture(tone));
        rig.Engine.ToggleMode = true;
        rig.Engine.AutoStopSilenceSeconds = 0.5;

        rig.Hotkey.Press();
        await rig.SentAsync(2);
        await rig.IdleAsync();

        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task Escape_lifts_the_key()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Cancel.Press();
        await rig.SentAsync(2);
        await rig.IdleAsync();

        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task A_capture_failure_lifts_the_key_and_the_later_release_adds_nothing()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Capture.Fail();
        await rig.SentAsync(2);

        rig.Engine.State.ShouldBe(DictationState.Recording);
        Sent(rig).ShouldBe([Down, Up]);

        rig.Hotkey.Release();
        await rig.IdleAsync();
        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task A_capture_that_ends_by_itself_lifts_the_key()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Capture.EndQuietly();
        await rig.SentAsync(2);

        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task A_stopped_capture_finishing_late_does_not_unmute_the_next_dictation()
    {
        var rig = new Rig();
        var linger = new TaskCompletionSource();
        rig.Capture.Linger = linger;

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await rig.IdleAsync();

        rig.Hotkey.Press();
        await rig.SentAsync(3);
        linger.SetResult();
        await Task.Delay(30);

        Sent(rig).ShouldBe([Down, Up, Down]);
    }

    [Fact]
    public async Task Dispose_has_sent_the_key_up_by_the_time_it_returns()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        await rig.Engine.DisposeAsync();

        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task With_the_setting_off_no_key_moves()
    {
        var rig = new Rig { Enabled = false };

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await rig.IdleAsync();
        await rig.Engine.DisposeAsync();

        rig.Keys.Attempts.ShouldBe(0);
    }

    [Fact]
    public async Task The_setting_is_read_at_each_press()
    {
        var rig = new Rig { Enabled = false };

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await rig.IdleAsync();

        rig.Enabled = true;
        rig.Hotkey.Press();
        await rig.SentAsync(1);

        Sent(rig).ShouldBe([Down]);
    }

    [Fact]
    public async Task Turning_the_setting_off_mid_dictation_still_lifts_the_key()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Enabled = false;
        rig.Hotkey.Release();
        await rig.SentAsync(2);

        Sent(rig).ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task A_repeated_press_sends_no_second_down()
    {
        var rig = new Rig();

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Press();
        await Task.Delay(20);

        Sent(rig).ShouldBe([Down]);
    }

    [Fact]
    public async Task A_quick_tap_stays_down_then_up_and_never_opens_the_microphone()
    {
        var rig = new Rig();
        using var slow = new ManualResetEventSlim();
        rig.Keys.Hold = slow;

        rig.Hotkey.Press();
        rig.Hotkey.Release();
        await rig.IdleAsync();
        slow.Set();
        await rig.SentAsync(2);

        Sent(rig).ShouldBe([Down, Up]);
        await Task.Delay(20);
        rig.Capture.Starts.ShouldBe(0);
    }

    [Fact]
    public async Task The_cleanup_and_command_chords_mute_too()
    {
        foreach (var chord in new Func<Rig, FakeHotkeySource>[] { r => r.Cleanup, r => r.Command })
        {
            var rig = new Rig();

            chord(rig).Press();
            await rig.RecordingAsync();
            chord(rig).Release();
            await rig.SentAsync(2);

            Sent(rig).ShouldBe([Down, Up]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Start_lifts_a_key_a_crash_left_held_whatever_the_setting(bool enabled)
    {
        var rig = new Rig { Enabled = enabled };

        rig.Engine.Start();
        await rig.SentAsync(1);

        Sent(rig).ShouldBe([Up]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_that_cannot_be_sent_costs_a_notice_and_not_the_dictation(bool throws)
    {
        var rig = new Rig();
        rig.Keys.Outcome = () => throws ? throw new InvalidOperationException("blocked") : false;

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        await UntilAsync(() => rig.Engine.Notice.Length > 0);
        rig.Engine.Notice.ShouldStartWith("Could not mute voice chat");

        rig.Hotkey.Release();
        await rig.IdleAsync();
        rig.Injector.Injected.ShouldBe(["bonjour"]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_report_that_throws_costs_nothing_either(bool throws)
    {
        var rig = new Rig(report: _ => throw new InvalidOperationException("no pill"));
        rig.Keys.Outcome = () => throws ? throw new InvalidOperationException("blocked") : false;

        rig.Hotkey.Press();
        await rig.RecordingAsync();
        rig.Hotkey.Release();
        await rig.SentAsync(2);
        await rig.IdleAsync();

        Sent(rig).ShouldBe([Down, Up]);
        rig.Injector.Injected.ShouldBe(["bonjour"]);
    }

    [Fact]
    public async Task Mute_returns_to_the_hook_before_the_key_is_sent()
    {
        var keys = new RecordingKeySender();
        using var slow = new ManualResetEventSlim();
        keys.Hold = slow;
        var muter = new VoiceChatMuter(keys, () => true);

        var down = muter.Mute();
        down.IsCompleted.ShouldBeFalse();

        slow.Set();
        await down;
        keys.Sent.ShouldBe([Down]);
    }

    [Fact]
    public async Task A_second_mute_sends_no_second_down()
    {
        var keys = new RecordingKeySender();
        var muter = new VoiceChatMuter(keys, () => true);

        await muter.Mute();
        await muter.Mute();

        keys.Sent.ShouldBe([Down]);
    }

    [Fact]
    public async Task The_up_waits_for_the_down_to_finish()
    {
        var keys = new RecordingKeySender();
        using var slow = new ManualResetEventSlim();
        keys.Hold = slow;
        var muter = new VoiceChatMuter(keys, () => true);

        _ = muter.Mute();
        var up = muter.Unmute();
        await UntilAsync(() => keys.Attempts >= 1);
        await Task.Delay(30);
        keys.Attempts.ShouldBe(1);

        slow.Set();
        await up;
        keys.Sent.ShouldBe([Down, Up]);
    }

    [Fact]
    public async Task No_up_is_sent_without_a_down()
    {
        var keys = new RecordingKeySender();
        var muter = new VoiceChatMuter(keys, () => true);

        await muter.Unmute();

        keys.Attempts.ShouldBe(0);
    }
}
