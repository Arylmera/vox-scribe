using System.IO;
using Shouldly;
using VoxScribe.App;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.AppTests;

/// <summary>
/// What every exit runs. Which lifetime event starts it is not reachable here: a real
/// <c>Shutdown()</c> ends the dispatcher the whole headless session shares.
/// </summary>
public sealed class TearDownTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private sealed class Disposable(Func<ValueTask> dispose) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => dispose();
    }

    [Fact]
    public async Task Quitting_mid_dictation_lifts_the_key()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var keys = new RecordingKeySender();
        var hotkey = new FakeHotkeySource();
        var capture = FakeAudioCapture.Tone(60);
        var engine = new DictationEngine(
            capture, hotkey, new FakeTranscriber("bonjour"), new RecordingTextInjector(), () => [], new FakeClock(),
            voiceChat: new VoiceChatMuter(keys, () => true));
        var composition = new Composition(
            new AppSettings(Path.Combine(dir, "settings.json")),
            new DictionaryFile(Path.Combine(dir, "dictionary.json")),
            new TranscriptStore(Path.Combine(dir, "transcripts.jsonl")),
            engine, platformAvailable: true, injector: null, readAloud: null, claude: null);

        hotkey.Press();
        for (var i = 0; i < 300 && !capture.IsCapturing; i++) await Task.Delay(1);
        capture.IsCapturing.ShouldBeTrue();

        App.App.DisposeWithin(composition, Limit, _ => { });

        keys.Sent.ShouldBe([(VoiceChatMuter.Key, true), (VoiceChatMuter.Key, false)]);
    }

    [Fact]
    public void A_teardown_that_throws_is_reported_and_stays_out_of_the_exit()
    {
        var reports = new List<string>();

        App.App.DisposeWithin(
            new Disposable(() => throw new InvalidOperationException("capture already gone")), Limit, reports.Add);

        reports.ShouldHaveSingleItem().ShouldContain("capture already gone");
    }

    [Fact]
    public void A_teardown_that_blocks_cannot_hold_the_exit_past_the_limit()
    {
        using var never = new ManualResetEventSlim();
        var reports = new List<string>();

        App.App.DisposeWithin(
            new Disposable(() => { never.Wait(TimeSpan.FromSeconds(2)); return ValueTask.CompletedTask; }),
            TimeSpan.FromMilliseconds(50), reports.Add);

        reports.ShouldHaveSingleItem().ShouldContain("gave up");
        never.Set();
    }
}
