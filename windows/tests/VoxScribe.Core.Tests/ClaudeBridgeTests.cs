using System.Diagnostics;
using System.Text.Json;
using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// The app side of the Claude Code band: which session is armed, handing it a dictation, and
/// knowing whether it arrived. The module is a stand-in written in each test.
/// </summary>
public sealed class ClaudeBridgeTests : IDisposable
{
    private const string Session = "3f2c9a10-1b2c-4d5e-8f90-a1b2c3d4e5f6";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "vox-claude-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new();

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private ClaudeBridge Build(TimeSpan? ackTimeout = null, TimeProvider? time = null)
    {
        var bridge = new ClaudeBridge(_dir, _clock, ackTimeout ?? TimeSpan.FromSeconds(2), time);
        Directory.CreateDirectory(Path.Combine(_dir, "outbox"));
        return bridge;
    }

    private void Arm(string session, TimeSpan age) =>
        File.WriteAllText(Path.Combine(_dir, "target.json"), JsonSerializer.Serialize(new
        {
            session_id = session,
            beat = (_clock.Now - age).ToUnixTimeMilliseconds(),
        }));

    /// <summary>Plays the module: waits for this session's outbox, then acknowledges it.</summary>
    private Task<string> AcknowledgeAsync(string session) => Task.Run(async () =>
    {
        var outbox = Path.Combine(_dir, "outbox", session + ".json");
        for (var i = 0; i < 400 && !File.Exists(outbox); i++) await Task.Delay(10);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(outbox));
        var id = json.RootElement.GetProperty("id").GetString()!;
        await File.WriteAllTextAsync(Path.Combine(_dir, "outbox", id + ".ack"), "");
        return json.RootElement.GetProperty("text").GetString()!;
    });

    [Fact]
    public void Nothing_armed_means_no_target()
    {
        using var bridge = Build();
        bridge.LiveTarget().ShouldBeNull();
    }

    [Fact]
    public void A_fresh_beat_is_a_live_target()
    {
        using var bridge = Build();
        Arm(Session, TimeSpan.FromSeconds(5.9));
        bridge.LiveTarget().ShouldBe(Session);
    }

    /// <summary>A session that crashed while armed must not swallow the next dictation.</summary>
    [Fact]
    public void A_stale_beat_is_no_target()
    {
        using var bridge = Build();
        Arm(Session, TimeSpan.FromSeconds(6.1));
        bridge.LiveTarget().ShouldBeNull();
    }

    [Theory]
    [InlineData("""[1]""")]
    [InlineData("""{"session_id":1,"beat":1}""")]
    [InlineData("""{"session_id":"abc","beat":"now"}""")]
    [InlineData("""{"session_id":"abc\ud83d","beat":1}""")]
    public void A_target_of_another_shape_is_no_target(string json)
    {
        using var bridge = Build();
        File.WriteAllText(Path.Combine(_dir, "target.json"), json);

        bridge.LiveTarget().ShouldBeNull();
    }

    /// <summary>The session id becomes a file name: anything but a plain id is refused.</summary>
    [Theory]
    [InlineData("..\\..\\evil")]
    [InlineData("a/b")]
    [InlineData("")]
    public void A_session_id_that_is_not_a_plain_id_is_no_target(string session)
    {
        using var bridge = Build();
        Arm(session, TimeSpan.Zero);
        bridge.LiveTarget().ShouldBeNull();
    }

    [Fact]
    public void A_corrupt_target_file_is_no_target()
    {
        using var bridge = Build();
        File.WriteAllText(Path.Combine(_dir, "target.json"), "{ not json");
        bridge.LiveTarget().ShouldBeNull();
    }

    /// <summary>
    /// The module rewrites target.json non-atomically every beat; a read landing mid-write
    /// must retry rather than fall back to the window-title path for a session still armed.
    /// </summary>
    [Fact]
    public void A_target_file_corrupt_mid_write_is_still_found_on_retry()
    {
        using var bridge = Build();
        File.WriteAllText(Path.Combine(_dir, "target.json"), "{ not json");

        // A dedicated OS thread, not the (possibly busy) thread pool, so the rewrite lands
        // well inside the retry window regardless of what else is running concurrently.
        // Thread.Sleep under ~15 ms is imprecise on Windows (rounds to the timer quantum),
        // which raced against the product's own retry sleep; a busy-wait on a stopwatch is
        // not.
        var rewrite = new Thread(() =>
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 5) Thread.SpinWait(500);

            // The read under test may hold the file: uncaught here, that kills the whole test host.
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    Arm(Session, TimeSpan.Zero);
                    return;
                }
                catch (IOException) when (attempt < 2000)
                {
                    Thread.Sleep(1);
                }
            }
        });
        rewrite.Start();

        try
        {
            bridge.LiveTarget().ShouldBe(Session);
        }
        finally
        {
            rewrite.Join();
        }
    }

    [Fact]
    public async Task No_target_writes_nothing()
    {
        using var bridge = Build();

        (await bridge.TryDeliverAsync("bonjour", CancellationToken.None)).ShouldBe(ClaudeDelivery.NoTarget);

        Directory.GetFiles(Path.Combine(_dir, "outbox")).ShouldBeEmpty();
    }

    [Fact]
    public async Task An_acknowledged_dictation_is_delivered_and_cleaned_up()
    {
        var time = new ManualTime();
        using var bridge = Build(time: time);
        Arm(Session, TimeSpan.Zero);
        var module = AcknowledgeAsync(Session);

        // The module answers before the bridge's clock moves: a slow disk is not a silent module.
        var delivery = bridge.TryDeliverAsync("lance les tests", CancellationToken.None);
        (await module).ShouldBe("lance les tests");
        for (var i = 0; i < 3000 && !time.IsAwaited && !delivery.IsCompleted; i++) await Task.Delay(1);
        time.Advance(TimeSpan.FromMilliseconds(50));

        (await delivery.WaitAsync(TimeSpan.FromSeconds(30))).ShouldBe(ClaudeDelivery.Delivered);
        Directory.GetFiles(Path.Combine(_dir, "outbox")).ShouldBeEmpty("outbox and ack are removed once delivered");
    }

    /// <summary>Without an ack the outbox is withdrawn, so a late module cannot submit it.</summary>
    [Fact]
    public async Task No_ack_is_not_acknowledged_and_the_outbox_is_withdrawn()
    {
        using var bridge = Build(TimeSpan.FromMilliseconds(200));
        Arm(Session, TimeSpan.Zero);

        var result = await bridge.TryDeliverAsync("bonjour", CancellationToken.None);

        result.ShouldBe(ClaudeDelivery.NotAcknowledged);
        File.Exists(Path.Combine(_dir, "outbox", Session + ".json")).ShouldBeFalse();
    }

    [Fact]
    public async Task Status_names_the_target_only_for_a_command_in_progress()
    {
        using var bridge = Build();
        Arm(Session, TimeSpan.Zero);

        bridge.PublishStatus(DictationState.Recording, command: true);
        (await StatusAsync("listening")).ShouldBe(Session);

        bridge.PublishStatus(DictationState.Transcribing, command: true);
        (await StatusAsync("transcribing")).ShouldBe(Session);

        bridge.PublishStatus(DictationState.Recording, command: false);
        (await StatusAsync("listening")).ShouldBeNull();

        bridge.PublishStatus(DictationState.Idle, command: false);
        (await StatusAsync("idle")).ShouldBeNull();
    }

    [Fact]
    public async Task Status_carries_the_theme_accent_when_one_is_given()
    {
        using var bridge = Build();
        bridge.PublishStatus(DictationState.Idle, command: false);
        await StatusAsync("idle");
        File.ReadAllText(Path.Combine(_dir, "status.json")).ShouldNotContain("accent");

        bridge.Accent = () => ("#3DDC84", "#0F7B45");
        bridge.PublishStatus(DictationState.Recording, command: false);
        await StatusAsync("listening");

        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "status.json")));
        json.RootElement.GetProperty("accent_dark").GetString().ShouldBe("#3DDC84");
        json.RootElement.GetProperty("accent_light").GetString().ShouldBe("#0F7B45");
    }

    [Fact]
    public async Task Closing_removes_the_status_so_every_band_hides_at_once()
    {
        var bridge = Build();
        bridge.PublishStatus(DictationState.Idle, command: false);
        await StatusAsync("idle");

        bridge.Dispose();
        var status = Path.Combine(_dir, "status.json");
        File.Exists(status).ShouldBeFalse();

        bridge.PublishStatus(DictationState.Recording, command: false); // a late state change
        await Task.Delay(300);
        File.Exists(status).ShouldBeFalse();
    }

    /// <summary>Waits for status.json to reach <paramref name="state"/>; returns its session.</summary>
    private async Task<string?> StatusAsync(string state)
    {
        for (var i = 0; i < 200; i++)
        {
            try
            {
                // Shared as the module's reads are: a plain read would block the replace it waits for.
                await using var file = new FileStream(Path.Combine(_dir, "status.json"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var json = await JsonDocument.ParseAsync(file);
                var root = json.RootElement;
                if (root.GetProperty("state").GetString() == state)
                {
                    root.GetProperty("beat").GetInt64().ShouldBe(_clock.Now.ToUnixTimeMilliseconds());
                    var session = root.GetProperty("session_id");
                    return session.ValueKind == JsonValueKind.Null ? null : session.GetString();
                }
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                // Mid-replace; try again.
            }

            await Task.Delay(10);
        }

        throw new ShouldAssertException($"status.json never reached \"{state}\"");
    }

    [Theory]
    [InlineData("start", MicAction.Start)]
    [InlineData("stop", MicAction.Stop)]
    [InlineData("cancel", MicAction.Cancel)]
    public void A_mic_request_is_read(string action, MicAction expected)
    {
        var now = _clock.Now.ToUnixTimeMilliseconds();
        var json = JsonSerializer.Serialize(new { session_id = Session, action, ts = now - 500 });

        ClaudeBridge.ParseMic(json, now).ShouldBe((Session, expected, now - 500));
    }

    /// <summary>A request left on disk by an earlier run must not start a recording.</summary>
    [Fact]
    public void An_old_mic_request_is_ignored()
    {
        var now = _clock.Now.ToUnixTimeMilliseconds();
        var json = JsonSerializer.Serialize(new { session_id = Session, action = "start", ts = now - 10_001 });

        ClaudeBridge.ParseMic(json, now).ShouldBeNull();
    }

    [Theory]
    [InlineData("{ broken")]
    [InlineData("{\"session_id\":\"a/b\",\"action\":\"start\",\"ts\":0}")]
    [InlineData("{\"session_id\":\"abc\",\"action\":\"explode\",\"ts\":0}")]
    public void A_malformed_mic_request_is_ignored(string json) =>
        ClaudeBridge.ParseMic(json, 0).ShouldBeNull();

    /// <summary>A late re-raise of the same request (antivirus, indexer) must not start a second recording.</summary>
    [Fact]
    public async Task A_late_re_raise_of_the_same_mic_request_is_raised_once()
    {
        using var bridge = new ClaudeBridge(_dir);
        var seen = new List<MicAction>();
        bridge.Mic += (_, a) => { lock (seen) seen.Add(a); };
        bridge.Start();

        var json = JsonSerializer.Serialize(new { session_id = Session, action = "start", ts = DateTimeOffset.Now.ToUnixTimeMilliseconds() });
        File.WriteAllText(Path.Combine(_dir, "mic.json"), json);

        // Wait for the first Start to land before re-raising, so the debounce has already
        // settled on the first write and cannot simply collapse both writes into one.
        for (var i = 0; i < 300 && seen.Count == 0; i++) await Task.Delay(10);
        lock (seen) seen.ShouldBe([MicAction.Start]);

        File.WriteAllText(Path.Combine(_dir, "mic.json"), json); // a late re-raise of the identical request

        await Task.Delay(400); // well past the 100 ms debounce
        lock (seen) seen.ShouldBe([MicAction.Start]);
    }
}
