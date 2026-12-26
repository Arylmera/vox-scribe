using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// The Orca chord sends to the last Orca chat you wrote in, never to a worker, and never types.
/// </summary>
public sealed class OrcaChatTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"vox-orca-{Guid.NewGuid():N}");

    public OrcaChatTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Line(string session, long ts, string head) =>
        $$"""{"orca_session_id":"{{session}}","ts":{{ts}},"head":{{System.Text.Json.JsonSerializer.Serialize(head)}}}""";

    private sealed class FakeSender(string? error = null, string? name = null) : IOrcaClient
    {
        public List<(string Session, string Text)> Sent { get; } = [];

        public Task<string?> SendAsync(string sessionId, string text, CancellationToken cancellationToken)
        {
            Sent.Add((sessionId, text));
            return Task.FromResult(error);
        }

        public Task<string?> DescribeAsync(string sessionId, CancellationToken cancellationToken) =>
            Task.FromResult(name);
    }

    [Fact]
    public void The_newest_prompt_you_wrote_wins()
    {
        OrcaChat.LastChat([
            Line("old", 100, "first"),
            Line("new", 300, "second"),
            Line("middle", 200, "third"),
        ]).ShouldBe("new");
    }

    /// <summary>A worker started after your last message must not become the target.</summary>
    [Fact]
    public void A_worker_dispatch_is_skipped()
    {
        OrcaChat.LastChat([
            Line("mine", 100, "lance les tests"),
            Line("worker", 200, "You are working inside Orca, a multi-agent IDE. You are a dispatched worker."),
        ]).ShouldBe("mine");
    }

    /// <summary>A coordinator receives its workers' mail as prompts: that is not you writing.</summary>
    [Fact]
    public void Orchestration_mail_is_skipped()
    {
        OrcaChat.LastChat([
            Line("mine", 100, "fais la review"),
            Line("coordinator", 200, "──── From: RUN:RUN_FCDE (run:run_fcde) (status) ────\nSubject: done"),
        ]).ShouldBe("mine");
    }

    /// <summary>After a restart Orca resumes every chat it cut off: none of them is where you wrote.</summary>
    [Theory]
    [InlineData("Orca restarted, so your previous reply was cut off. Continue.")]
    [InlineData("Orca restarted. Resume the original unfinished user task.")]
    public void A_restart_resume_is_skipped(string head)
    {
        OrcaChat.LastChat([
            Line("mine", 100, "fais la review"),
            Line("resumed", 200, head),
        ]).ShouldBe("mine");
    }

    /// <summary>A dictation that starts with "--now" must stay text, never become a flag.</summary>
    [Theory]
    [InlineData("--now hello")]
    [InlineData("--help")]
    [InlineData("-x")]
    public void A_dictation_never_reads_as_a_flag(string text)
    {
        var args = OrcaCli.SendArguments("abc", text);

        args.ShouldBe(["agent", "send", "--id=orca_session_id:abc", $"--text={text}"]);
        args.Skip(2).ShouldAllBe(a => a.StartsWith("--id=", StringComparison.Ordinal) || a.StartsWith("--text=", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"orca_session_id":"a b","ts":5,"head":"x"}""")]
    [InlineData("""{"orca_session_id":"--now","ts":5,"head":"x"}""")]
    [InlineData("""{"ts":5,"head":"x"}""")]
    [InlineData("""{"orca_session_id":"ok","head":"x"}""")]
    [InlineData("""["ok"]""")]
    [InlineData("""{"orca_session_id":"ok","ts":"yesterday","head":"x"}""")]
    [InlineData("""{"orca_session_id":"ok","ts":5,"head":"cut \ud83d"}""")]
    public void A_malformed_line_is_skipped(string bad)
    {
        OrcaChat.LastChat([Line("good", 1, "x"), bad]).ShouldBe("good");
    }

    [Fact]
    public void No_log_means_no_target()
    {
        new OrcaChat(_dir, new FakeSender()).Target().ShouldBeNull();
    }

    [Fact]
    public async Task It_sends_to_the_target_through_the_sender()
    {
        File.WriteAllText(Path.Combine(_dir, "prompts.jsonl"), Line("abc-123", 1, "salut") + "\n");
        var sender = new FakeSender();

        var (outcome, error) = await new OrcaChat(_dir, sender).TryDeliverAsync("lance les tests", CancellationToken.None);

        outcome.ShouldBe(OrcaDelivery.Delivered);
        error.ShouldBeNull();
        sender.Sent.ShouldBe([("abc-123", "lance les tests")]);
    }

    [Fact]
    public async Task No_target_sends_nothing()
    {
        var sender = new FakeSender();

        var (outcome, _) = await new OrcaChat(_dir, sender).TryDeliverAsync("x", CancellationToken.None);

        outcome.ShouldBe(OrcaDelivery.NoTarget);
        sender.Sent.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_refusal_is_a_failure_with_its_reason()
    {
        File.WriteAllText(Path.Combine(_dir, "prompts.jsonl"), Line("abc", 1, "x") + "\n");

        var (outcome, error) = await new OrcaChat(_dir, new FakeSender("chat not found")).TryDeliverAsync("x", CancellationToken.None);

        outcome.ShouldBe(OrcaDelivery.Failed);
        error.ShouldBe("chat not found");
    }

    [Fact]
    public async Task Settings_names_the_target_chat()
    {
        File.WriteAllText(Path.Combine(_dir, "prompts.jsonl"), Line("abc", 1, "x") + "\n");

        (await new OrcaChat(_dir, new FakeSender(name: "vox-scribe · Orca chord")).DescribeTargetAsync(CancellationToken.None))
            .ShouldBe("Target: vox-scribe · Orca chord");
        (await new OrcaChat(_dir, new FakeSender()).DescribeTargetAsync(CancellationToken.None))
            .ShouldContain("abc");
    }

    [Fact]
    public async Task Settings_says_when_there_is_no_target()
    {
        (await new OrcaChat(_dir, new FakeSender(name: "never asked")).DescribeTargetAsync(CancellationToken.None))
            .ShouldContain("none yet");
    }

    private const string AgentList = """
        {"id":"x","ok":true,"result":{"agents":[
          {"orcaSessionId":"other","repo":"Terra","title":"Plans"},
          {"orcaSessionId":"57af","repo":"vox-scribe","title":"Pour l'instant on a différents paramètres\ndans Voxcribe et je me demandais si ça serait possible"}
        ]}}
        """;

    [Fact]
    public void The_agent_list_gives_repo_and_a_short_title()
    {
        var name = OrcaCli.Describe(AgentList, "57af");

        name.ShouldNotBeNull();
        name.ShouldStartWith("vox-scribe · Pour l'instant on a différents paramètres dans");
        name.ShouldEndWith("…");
        name.ShouldNotContain("\n");
        OrcaCli.Describe(AgentList, "other").ShouldBe("Terra · Plans");
    }

    [Theory]
    [InlineData("missing")]
    public void An_unknown_chat_or_answer_describes_nothing(string session)
    {
        OrcaCli.Describe(AgentList, session).ShouldBeNull();
        OrcaCli.Describe("not json", "57af").ShouldBeNull();
        OrcaCli.Describe("""{"ok":false}""", "57af").ShouldBeNull();
    }

    /// <summary>The log only grows; past 1 MB it is cut to its tail, and the newest line survives.</summary>
    [Fact]
    public void A_large_log_is_trimmed_and_still_read()
    {
        var log = Path.Combine(_dir, "prompts.jsonl");
        using (var writer = new StreamWriter(log))
        {
            for (var i = 0; i < 12_000; i++) writer.Write(Line($"s{i % 7}", i, new string('x', 80)) + "\n");
            writer.Write(Line("latest", 99_999, "the last one") + "\n");
        }

        new FileInfo(log).Length.ShouldBeGreaterThan(1024 * 1024);

        new OrcaChat(_dir, new FakeSender()).Target().ShouldBe("latest");

        new FileInfo(log).Length.ShouldBeLessThan(128 * 1024);
        new OrcaChat(_dir, new FakeSender()).Target().ShouldBe("latest");
    }
}

/// <summary>The engine side of the Orca chord.</summary>
public sealed class OrcaChordTests
{
    private static (DictationEngine Engine, FakeHotkeySource Orca, FakeHotkeySource Plain,
        RecordingTextInjector Injector, FakeFocusAnchor Anchor, List<string> Delivered) Build(OrcaDelivery outcome)
    {
        var orca = new FakeHotkeySource();
        var plain = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        var anchor = new FakeFocusAnchor(injector);
        anchor.WindowTitles.Add("Claude");
        var delivered = new List<string>();

        var engine = new DictationEngine(
            FakeAudioCapture.Tone(0.4), plain, new FakeTranscriber("lance les tests"), injector,
            () => [], new FakeClock(), focusAnchor: anchor, orcaHotkey: orca)
        {
            DeliverToOrca = (text, _) =>
            {
                delivered.Add(text);
                return Task.FromResult<(OrcaDelivery, string?)>((outcome, outcome == OrcaDelivery.Failed ? "chat not found" : null));
            },
        };

        return (engine, orca, plain, injector, anchor, delivered);
    }

    private static async Task WaitAsync(DictationEngine engine, DictationState state)
    {
        for (var i = 0; i < 300 && engine.State != state; i++) await Task.Delay(1);
    }

    private static async Task DictateAsync(FakeHotkeySource hotkey, DictationEngine engine)
    {
        hotkey.Press();
        await WaitAsync(engine, DictationState.Recording);
        for (var i = 0; i < 300 && engine.Level == 0; i++) await Task.Delay(1);
        hotkey.Release();
        await WaitAsync(engine, DictationState.Idle);
    }

    [Fact]
    public async Task Delivered_types_nothing_and_touches_no_window()
    {
        var (engine, orca, _, injector, anchor, delivered) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;
        engine.AnchorFocus = true;

        await DictateAsync(orca, engine);

        delivered.ShouldBe(["lance les tests"]);
        injector.Injected.ShouldBeEmpty();
        injector.Enters.ShouldBe(0);
        anchor.LastFind.ShouldBeNull();
        anchor.Captures.ShouldBe(0, "the focused window is the game: it is never anchored or restored");
        engine.Journal.InjectedText.ShouldBeEmpty("undo must not backspace text that was never typed");
        engine.Notice.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OrcaDelivery.NoTarget, "No Orca chat")]
    [InlineData(OrcaDelivery.Failed, "chat not found")]
    public async Task A_failure_types_nothing_and_says_so(OrcaDelivery outcome, string notice)
    {
        var (engine, orca, _, injector, anchor, _) = Build(outcome);
        await using var _ = engine;

        await DictateAsync(orca, engine);

        injector.Injected.ShouldBeEmpty();
        injector.Enters.ShouldBe(0);
        anchor.LastFind.ShouldBeNull();
        engine.Notice.ShouldContain(notice);
    }

    [Fact]
    public async Task A_throwing_delivery_types_nothing()
    {
        var (engine, orca, _, injector, _, _) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;
        engine.DeliverToOrca = (_, _) => throw new InvalidOperationException("boom");

        await DictateAsync(orca, engine);

        injector.Injected.ShouldBeEmpty();
        engine.Notice.ShouldContain("boom");
    }

    [Fact]
    public async Task Without_a_delivery_it_types_nothing_and_says_so()
    {
        var (engine, orca, _, injector, _, _) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;
        engine.DeliverToOrca = null;

        await DictateAsync(orca, engine);

        injector.Injected.ShouldBeEmpty();
        engine.Notice.ShouldContain("not sent");
    }

    /// <summary>Conversation mode claims every chord, but this one names its own target.</summary>
    [Fact]
    public async Task Conversation_mode_does_not_take_the_orca_chord()
    {
        var (engine, orca, _, _, _, delivered) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;
        var claude = new List<string>();
        engine.SendEverything = () => true;
        engine.DeliverToClaude = (text, _) =>
        {
            claude.Add(text);
            return Task.FromResult(ClaudeDelivery.Delivered);
        };

        await DictateAsync(orca, engine);

        delivered.ShouldBe(["lance les tests"]);
        claude.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_badge_flag_follows_the_chord()
    {
        var (engine, orca, plain, _, _, _) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;

        orca.Press();
        await WaitAsync(engine, DictationState.Recording);
        engine.OrcaThisUtterance.ShouldBeTrue();
        engine.CommandThisUtterance.ShouldBeFalse();
        for (var i = 0; i < 300 && engine.Level == 0; i++) await Task.Delay(1);
        orca.Release();
        await WaitAsync(engine, DictationState.Idle);

        await DictateAsync(plain, engine);
        engine.OrcaThisUtterance.ShouldBeFalse();
    }

    [Fact]
    public async Task Incremental_typing_never_applies()
    {
        var (engine, orca, _, injector, _, delivered) = Build(OrcaDelivery.Delivered);
        await using var _ = engine;
        engine.IncrementalInjection = true;

        await DictateAsync(orca, engine);

        injector.Injected.ShouldBeEmpty();
        delivered.ShouldBe(["lance les tests"]);
    }
}
