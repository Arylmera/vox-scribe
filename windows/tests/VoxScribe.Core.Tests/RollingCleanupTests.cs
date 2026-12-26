using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Testing;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>A dictation is cleaned while it is spoken, one sentence behind the speaker.</summary>
public sealed class RollingCleanupTests
{
    /// <summary>A model that joins a sentence cut by a pause, and refuses what it does not know.</summary>
    private static Func<string, CancellationToken, Task<CleanupOutcome>> Model(List<string> asked, params (string Heard, string Clean)[] answers) =>
        (text, _) =>
        {
            asked.Add(text);
            var known = answers.FirstOrDefault(a => a.Heard == text);
            return Task.FromResult(new CleanupOutcome(known.Clean ?? text, Succeeded: known.Clean is not null));
        };

    private static async Task SayAsync(RollingCleanup rolling, params string[] phrases)
    {
        foreach (var phrase in phrases)
        {
            rolling.Add(phrase);
            await rolling.FinishAsync();
        }
    }

    [Fact]
    public async Task A_phrase_is_cleaned_with_the_sentence_it_may_continue_and_never_with_the_ones_before()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup(Model(asked,
            ("Il fait beau.", "Il fait beau."),
            ("Il fait beau. Je pense que.", "Il fait beau. Je pense que."),
            ("Je pense que. On peut sortir.", "Je pense qu'on peut sortir.")));

        await SayAsync(rolling, "Il fait beau.", "Je pense que.", "On peut sortir.");

        asked.ShouldBe(["Il fait beau.", "Il fait beau. Je pense que.", "Je pense que. On peut sortir."]);
        rolling.Settled.ShouldBe("Il fait beau. ");
        rolling.Text.ShouldBe("Il fait beau. Je pense qu'on peut sortir.");
        rolling.Failed.ShouldBeFalse();
    }

    [Fact]
    public async Task The_next_repair_starts_from_the_sentence_as_heard()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup(Model(asked,
            ("C'est prêt. Je veux euh un rapport chaque lundi avec", "C'est prêt. Je veux un rapport chaque lundi."),
            ("Je veux euh un rapport chaque lundi avec les chiffres.", "Je veux un rapport chaque lundi avec les chiffres.")));

        await SayAsync(rolling, "C'est prêt. Je veux euh un rapport chaque lundi avec", "les chiffres.");

        rolling.Text.ShouldBe("C'est prêt. Je veux un rapport chaque lundi avec les chiffres.");
    }

    [Fact]
    public async Task A_refused_phrase_stays_as_heard_and_the_sentences_before_stay_clean()
    {
        var rolling = new RollingCleanup(Model([], ("euh il fait beau.", "Il fait beau.")));

        await SayAsync(rolling, "euh il fait beau.", "euh on sort.");

        rolling.Text.ShouldBe("Il fait beau. euh on sort.");
        rolling.Failed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_refused_phrase_is_still_reported_once_later_sentences_are_clean()
    {
        var rolling = new RollingCleanup(Model([],
            ("Il fait beau.", "Il fait beau."), ("euh on sort. C'est la fin.", "euh on sort. C'est la fin.")));

        await SayAsync(rolling, "Il fait beau.", "Oui. euh on sort.", "C'est la fin.");

        rolling.Text.ShouldBe("Il fait beau. Oui. euh on sort. C'est la fin.");
        rolling.Failed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_later_repair_of_the_same_sentence_makes_up_for_a_refused_one()
    {
        var rolling = new RollingCleanup(Model([], ("Je pense que. On sort.", "Je pense qu'on sort.")));

        await SayAsync(rolling, "Je pense que.", "On sort.");

        rolling.Text.ShouldBe("Je pense qu'on sort.");
        rolling.Failed.ShouldBeFalse();
    }

    [Fact]
    public async Task Phrases_heard_during_a_repair_go_together_into_the_next_one()
    {
        var asked = new List<string>();
        var answer = new TaskCompletionSource<CleanupOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rolling = new RollingCleanup((text, _) =>
        {
            asked.Add(text);
            return asked.Count == 1 ? answer.Task : Task.FromResult(new CleanupOutcome(text, true));
        });

        rolling.Add("un");
        for (var i = 0; i < 1000 && asked.Count == 0; i++) await Task.Delay(1);
        rolling.Add("deux");
        rolling.Add("trois");
        rolling.Text.ShouldBe("un deux trois");

        answer.SetResult(new CleanupOutcome("Un", true));
        await rolling.FinishAsync();
        asked.ShouldBe(["un", "un deux trois"]);
    }

    [Fact]
    public async Task Words_joined_after_a_finished_sentence_are_kept()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup(Model(asked,
            ("Il fait beau. Il faut absolument. Prévenir euh toute l'équipe demain matin.",
                "Il fait beau. Il faut absolument prévenir toute l'équipe demain matin."),
            ("Il faut absolument. Prévenir euh toute l'équipe demain matin. Avant la réunion.",
                "Il faut absolument prévenir toute l'équipe demain matin avant la réunion.")));

        await SayAsync(rolling, "Il fait beau. Il faut absolument. Prévenir euh toute l'équipe demain matin.", "Avant la réunion.");

        rolling.Text.ShouldBe("Il fait beau. Il faut absolument prévenir toute l'équipe demain matin avant la réunion.");
    }

    [Fact]
    public async Task A_sentence_the_model_cut_in_two_is_not_said_twice()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup(Model(asked,
            ("C'est fini. On est partis et il fait vraiment beau maintenant.", "C'est fini. On est partis. Il fait vraiment beau maintenant."),
            ("Il fait vraiment beau maintenant. Tout va bien.", "Il fait vraiment beau maintenant. Tout va bien.")));

        await SayAsync(rolling, "C'est fini. On est partis et il fait vraiment beau maintenant.", "Tout va bien.");

        rolling.Text.ShouldBe("C'est fini. On est partis. Il fait vraiment beau maintenant. Tout va bien.");
    }

    [Fact]
    public async Task A_filler_that_stands_alone_is_not_said_twice()
    {
        var rolling = new RollingCleanup(Model([],
            ("Il fait beau. Euh. On sort.", "Il fait beau. Euh. On sort."), ("On sort. Oui.", "On sort. Oui."),
            ("Euh. On sort. Oui.", "Euh. On sort. Oui.")));

        await SayAsync(rolling, "Il fait beau. Euh. On sort.", "Oui.");

        rolling.Text.ShouldBe("Il fait beau. Euh. On sort. Oui.");
    }

    [Fact]
    public async Task A_phrase_without_an_answer_is_asked_again_with_the_next_one()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup((text, _) =>
        {
            asked.Add(text);
            return Task.FromResult(asked.Count == 1
                ? new CleanupOutcome(text, Succeeded: false, Answered: false)
                : new CleanupOutcome("Un deux.", Succeeded: true));
        });

        await SayAsync(rolling, "un");
        rolling.Unanswered.ShouldBeTrue();
        rolling.Failed.ShouldBeTrue();
        rolling.Text.ShouldBe("un");

        await SayAsync(rolling, "deux");
        asked.ShouldBe(["un", "un deux"]);
        rolling.Text.ShouldBe("Un deux.");
        rolling.Failed.ShouldBeFalse();
    }

    [Fact]
    public async Task A_silent_model_is_waited_for_once_after_release()
    {
        var asked = new List<string>();
        var first = new TaskCompletionSource<CleanupOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rolling = new RollingCleanup((text, _) =>
        {
            asked.Add(text);
            return first.Task;
        });

        rolling.Add("un");
        for (var i = 0; i < 1000 && asked.Count == 0; i++) await Task.Delay(1);
        rolling.Add("deux");
        first.SetResult(new CleanupOutcome("un", Succeeded: false, Answered: false));
        await rolling.FinishAsync();

        asked.Count.ShouldBe(1);
        rolling.Text.ShouldBe("un deux");
    }

    [Fact]
    public async Task After_a_silence_the_next_attempts_are_short_until_the_model_answers()
    {
        var time = new ManualTime();
        var asked = new List<CancellationToken>();
        var silent = true;
        var rolling = new RollingCleanup(async (text, token) =>
        {
            asked.Add(token);
            if (silent)
            {
                if (asked.Count == 2) await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new CleanupOutcome(text, Succeeded: false, Answered: false);
            }

            await Task.Delay(1, token);
            return new CleanupOutcome("Un deux trois.", Succeeded: true);
        }, time: time);

        var said = SayAsync(rolling, "un", "deux");
        for (var i = 0; i < 3000 && asked.Count < 2; i++) await Task.Delay(1);
        time.Advance(TimeSpan.FromSeconds(4.9));
        asked[1].IsCancellationRequested.ShouldBeFalse("five seconds, not less");
        time.Advance(TimeSpan.FromSeconds(0.1));
        await said.WaitAsync(TimeSpan.FromSeconds(30));
        asked.Select(token => token.IsCancellationRequested).ShouldBe([false, true]);
        rolling.Text.ShouldBe("un deux");

        silent = false;
        await SayAsync(rolling, "trois");
        rolling.Text.ShouldBe("Un deux trois.");
    }

    [Fact]
    public async Task After_two_misses_only_the_new_phrase_is_asked_for_and_no_word_is_lost()
    {
        var asked = new List<string>();
        var rolling = new RollingCleanup((text, _) =>
        {
            asked.Add(text);
            return Task.FromResult(asked.Count < 3
                ? new CleanupOutcome(text, Succeeded: false, Answered: false)
                : new CleanupOutcome(text.Replace("quatre", "4", StringComparison.Ordinal), Succeeded: true));
        });

        await SayAsync(rolling, "Un.", "Deux.");
        rolling.Unanswered.ShouldBeTrue();
        await SayAsync(rolling, "Trois.", "quatre.");

        asked[1].ShouldBe("Un. Deux.");
        asked[2].ShouldBe("Deux. Trois.");
        rolling.Unanswered.ShouldBeFalse();
        rolling.Text.ShouldBe("Un. Deux. Trois. 4.");
        rolling.Failed.ShouldBeTrue();
    }

    [Fact]
    public async Task One_answer_after_a_silence_gives_the_model_its_full_time_back()
    {
        var hurried = new List<bool>();
        var rolling = new RollingCleanup((text, token) =>
        {
            // With no limit the source behind the token never fires; with one it does, well inside a second.
            hurried.Add(token.WaitHandle.WaitOne(hurried.Count > 0 ? 1000 : 0));
            return Task.FromResult(hurried.Count == 1
                ? new CleanupOutcome(text, Succeeded: false, Answered: false)
                : new CleanupOutcome(text, Succeeded: true));
        }, afterSilence: TimeSpan.FromMilliseconds(100));

        await SayAsync(rolling, "un");
        await SayAsync(rolling, "deux");
        await SayAsync(rolling, "trois");

        hurried[^1].ShouldBeFalse();
    }

    [Fact]
    public async Task A_model_that_ignores_the_limit_is_not_waited_for()
    {
        var rolling = new RollingCleanup(
            (_, _) => new TaskCompletionSource<CleanupOutcome>().Task, limit: TimeSpan.FromMilliseconds(50));

        await SayAsync(rolling, "un").WaitAsync(TimeSpan.FromSeconds(10));

        rolling.Text.ShouldBe("un");
        rolling.Unanswered.ShouldBeTrue();
    }

    [Fact]
    public async Task A_repair_that_throws_leaves_the_words_as_heard()
    {
        var rolling = new RollingCleanup((_, _) => throw new InvalidOperationException());

        await SayAsync(rolling, "un", "deux");

        rolling.Text.ShouldBe("un deux");
        rolling.Failed.ShouldBeTrue();
    }

    [Fact]
    public async Task A_display_that_throws_does_not_stop_the_cleanup()
    {
        var rolling = new RollingCleanup(Model([], ("un", "Un"), ("un deux", "Un deux")), () => throw new InvalidOperationException());

        await SayAsync(rolling, "un", "deux");

        rolling.Text.ShouldBe("Un deux");
    }

    [Fact]
    public async Task A_spoken_line_break_survives_a_refused_phrase()
    {
        var rolling = new RollingCleanup(Model([], ("Bonjour Paul.\n", "Bonjour Paul.")));

        await SayAsync(rolling, "Bonjour Paul.\n", "euh je viens.");

        rolling.Text.ShouldBe("Bonjour Paul.\neuh je viens.");
    }

    [Fact]
    public async Task The_number_of_a_list_item_does_not_end_a_sentence()
    {
        var rolling = new RollingCleanup(Model([], ("un lait deux pain", "1. Lait\n2. Pain")));

        await SayAsync(rolling, "un lait deux pain");

        rolling.Settled.ShouldBe("1. Lait\n");
    }

    [Fact]
    public async Task A_stopped_cleanup_no_longer_waits_for_the_model()
    {
        var never = new TaskCompletionSource<CleanupOutcome>();
        var rolling = new RollingCleanup((_, _) => never.Task);

        rolling.Add("un");
        rolling.Stop();

        await rolling.FinishAsync().WaitAsync(TimeSpan.FromSeconds(10));
        rolling.Text.ShouldBe("un");
    }

    private static async Task<(DictationEngine Engine, RecordingTextInjector Injector, DictationResult? Result)> DictateAsync(
        string[] heard, Func<string, CancellationToken, Task<CleanupOutcome>> clean, Action<DictationEngine>? set = null,
        bool cleanKey = true, bool cancel = false)
    {
        var plain = new FakeHotkeySource();
        var cleanup = new FakeHotkeySource();
        var injector = new RecordingTextInjector();
        DictationResult? result = null;
        var microphone = FakeAudioCapture.Phrases(heard.Length);
        var transcriber = new FakeTranscriber(heard);
        await using var engine = new DictationEngine(
            microphone, plain, transcriber, injector, () => [], new FakeClock(), cleanup)
        {
            Cleanup = clean,
        };
        engine.Completed += (_, r) => result = r;
        set?.Invoke(engine);

        var key = cleanKey ? cleanup : plain;
        key.Press();
        await microphone.Played.WaitAsync(TimeSpan.FromSeconds(30));

        // The last phrase is heard at release only: wait for the one before it.
        for (var i = 0; i < 2000 && transcriber.SegmentLengths.Count < heard.Length - 1; i++)
            await Task.Delay(1);
        if (cancel) await engine.CancelAsync();
        else key.Release();
        for (var i = 0; i < 5000 && engine.State != DictationState.Idle; i++) await Task.Delay(1);
        return (engine, injector, result);
    }

    private static readonly string[] Heard = ["euh il fait beau.", "on sort.", "c'est la fin."];

    private static Task<CleanupOutcome> Tidy(string text, CancellationToken _) =>
        Task.FromResult(new CleanupOutcome(text.Replace("euh il", "Il", StringComparison.Ordinal), Succeeded: true));

    [Fact]
    public async Task A_cleaned_dictation_is_typed_once_on_release_by_default()
    {
        var (_, injector, result) = await DictateAsync(Heard, Tidy);

        injector.Injected.ShouldBe(["Il fait beau. on sort. c'est la fin."]);
        result!.Text.ShouldBe("Il fait beau. on sort. c'est la fin.");
        result.RawText.ShouldBe("euh il fait beau. on sort. c'est la fin.");
        result.CleanupFailed.ShouldBe(false);
    }

    [Fact]
    public async Task As_you_speak_types_each_clean_sentence_once_it_is_settled()
    {
        var (engine, injector, result) = await DictateAsync(Heard, Tidy, e => e.IncrementalInjection = true);

        string.Concat(injector.Injected).ShouldBe("Il fait beau. on sort. c'est la fin.");
        injector.Injected.Count.ShouldBeGreaterThan(1);
        injector.Injected[0].ShouldStartWith("Il fait beau.");
        engine.Journal.InjectedText.ShouldBe(result!.Text);
    }

    [Fact]
    public async Task As_you_speak_never_types_a_sentence_that_may_still_go_on()
    {
        var (_, injector, _) = await DictateAsync(["Je pense que.", "On sort.", "C'est la fin."],
            (text, _) => Task.FromResult(new CleanupOutcome(text.Replace("que. On", "qu'on", StringComparison.Ordinal), true)),
            e => e.IncrementalInjection = true);

        string.Concat(injector.Injected).ShouldBe("Je pense qu'on sort. C'est la fin.");
    }

    [Fact]
    public async Task A_cancelled_dictation_takes_its_clean_sentences_back()
    {
        var (_, injector, result) = await DictateAsync(Heard, Tidy, e => e.IncrementalInjection = true, cancel: true);

        result.ShouldBeNull();
        injector.Backspaces.ShouldBe(string.Concat(injector.Injected).Length);
    }

    [Fact]
    public async Task A_raw_dictation_is_cleaned_from_its_start_once_a_rule_finds_something()
    {
        var asked = new List<string>();
        var (_, injector, _) = await DictateAsync(["il fait beau.", "euh on sort.", "c'est la fin."],
            (text, token) =>
            {
                asked.Add(text);
                return Tidy(text, token);
            }, e => e.AutoCleanup = true, cleanKey: false);

        asked[0].ShouldBe("il fait beau. euh on sort.");
        injector.Injected.Count.ShouldBe(1);
    }

    [Fact]
    public async Task A_list_is_laid_out_from_the_whole_dictation()
    {
        var asked = new List<string>();
        var (_, injector, _) = await DictateAsync(["des pommes.", "des poires.", "en liste fin."],
            (text, _) =>
            {
                asked.Add(text);
                return Task.FromResult(new CleanupOutcome(text == "des pommes. des poires. en liste fin." ? "- pommes\n- poires" : text, true));
            });

        asked[^1].ShouldBe("des pommes. des poires. en liste fin.");
        injector.Injected.ShouldBe(["- pommes\n- poires"]);
    }

    [Fact]
    public async Task A_list_the_model_made_on_its_own_is_laid_out_from_the_whole_dictation()
    {
        var (_, injector, _) = await DictateAsync(["il faut du lait.", "des oeufs.", "et du pain fin."],
            (text, _) => Task.FromResult(new CleanupOutcome(text switch
            {
                "il faut du lait. des oeufs." => "Il faut :\n- du lait\n- des oeufs",
                "il faut du lait. des oeufs. et du pain fin." => "Il faut :\n- du lait\n- des oeufs\n- du pain fin",
                _ => text,
            }, true)));

        injector.Injected.ShouldBe(["Il faut :\n- du lait\n- des oeufs\n- du pain fin"]);
    }

    [Fact]
    public async Task A_silent_model_is_not_asked_for_the_layout()
    {
        var asked = new List<string>();
        var (_, injector, result) = await DictateAsync(["des pommes.", "en liste fin."],
            (text, _) =>
            {
                asked.Add(text);
                return Task.FromResult(new CleanupOutcome(text, Succeeded: false, Answered: false));
            });

        asked.ShouldBeUnique();
        injector.Injected.ShouldBe(["des pommes. en liste fin."]);
        result!.CleanupFailed.ShouldBe(true);
    }

    private static void LiveAuto(DictationEngine engine)
    {
        engine.IncrementalInjection = true;
        engine.AutoCleanup = true;
    }

    [Fact]
    public async Task While_you_speak_only_a_raw_phrase_that_needs_it_is_cleaned_before_it_is_typed()
    {
        var asked = new List<string>();
        var (_, injector, result) = await DictateAsync(["on sort.", "euh il fait beau.", "c'est la fin."],
            (text, token) =>
            {
                asked.Add(text);
                return Tidy(text, token);
            }, LiveAuto, cleanKey: false);

        asked.ShouldBe(["euh il fait beau."]);
        injector.Injected.ShouldBe(["on sort.", " Il fait beau.", " c'est la fin."]);
        result!.Text.ShouldBe("on sort. Il fait beau. c'est la fin.");
        result.RawText.ShouldBe("on sort. euh il fait beau. c'est la fin.");
        result.CleanupFailed.ShouldBe(false);
    }

    [Fact]
    public async Task While_you_speak_a_correction_of_words_already_typed_is_left_alone()
    {
        var (_, injector, result) = await DictateAsync(["on livre vendredi.", "Euh non, plutôt lundi fin."],
            (_, _) => Task.FromResult(new CleanupOutcome("Lundi fin.", Succeeded: true)), LiveAuto, cleanKey: false);

        result!.CleanupFailed.ShouldBe(true);
        injector.Injected.ShouldBe(["on livre vendredi.", " Euh non, plutôt lundi fin."]);
    }

    [Fact]
    public async Task While_you_speak_a_phrase_waits_for_its_limit_and_no_longer()
    {
        var (_, injector, result) = await DictateAsync(["euh un.", "deux fin."],
            (_, _) => new TaskCompletionSource<CleanupOutcome>().Task, engine =>
            {
                LiveAuto(engine);
                engine.PhraseLimit = TimeSpan.FromMilliseconds(300);
            }, cleanKey: false);

        string.Concat(injector.Injected).ShouldBe("euh un. deux fin.");
        result!.CleanupFailed.ShouldBe(true);
    }

    [Fact]
    public async Task While_you_speak_a_phrase_already_late_is_typed_without_blaming_the_model()
    {
        var asked = new List<string>();
        var (_, injector, _) = await DictateAsync(["euh un.", "euh deux.", "euh trois fin."],
            async (text, _) =>
            {
                asked.Add(text);
                if (asked.Count == 1) await Task.Delay(1000, CancellationToken.None);
                return new CleanupOutcome(text, Succeeded: true);
            }, engine =>
            {
                LiveAuto(engine);
                engine.PhraseLimit = TimeSpan.FromMilliseconds(1400);
            }, cleanKey: false);

        // The second phrase waited for the first; the last one is only heard at release.
        asked.ShouldBe(["euh un.", "euh trois fin."]);
        string.Concat(injector.Injected).ShouldBe("euh un. euh deux. euh trois fin.");
    }

    [Fact]
    public async Task While_you_speak_the_waits_of_several_phrases_do_not_add_up()
    {
        var asked = 0;
        string[] heard = [.. Enumerable.Range(0, 10).Select(i => $"euh mot{(char)('a' + i)}.")];
        var (_, injector, result) = await DictateAsync(heard,
            async (text, _) =>
            {
                asked++;
                await Task.Delay(200, CancellationToken.None);
                return new CleanupOutcome(text, Succeeded: true);
            }, engine =>
            {
                LiveAuto(engine);
                engine.PhraseLimit = TimeSpan.FromMilliseconds(700);
            }, cleanKey: false);

        asked.ShouldBeLessThan(heard.Length);
        string.Concat(injector.Injected).ShouldBe(string.Join(' ', heard));
        result!.CleanupFailed.ShouldBe(true);
    }

    [Fact]
    public async Task While_you_speak_a_cancel_does_not_wait_for_the_phrase_being_cleaned()
    {
        var (engine, injector, _) = await DictateAsync(["euh un.", "deux fin."],
            (_, _) => new TaskCompletionSource<CleanupOutcome>().Task, e =>
            {
                LiveAuto(e);
                e.PhraseLimit = TimeSpan.FromMinutes(10);
            }, cleanKey: false, cancel: true).WaitAsync(TimeSpan.FromSeconds(30));

        engine.State.ShouldBe(DictationState.Idle);
        injector.Injected.ShouldBeEmpty();
    }

    [Fact]
    public async Task While_you_speak_a_snippet_is_not_cleaned_and_the_model_is_warmed_at_press()
    {
        var asked = 0;
        var warmed = 0;
        await DictateAsync(["euh signature."],
            (text, token) =>
            {
                asked++;
                return Tidy(text, token);
            }, engine =>
            {
                LiveAuto(engine);
                engine.ExpandSnippet = _ => "Bien à vous";
                engine.WarmCleanup = () => warmed++;
            }, cleanKey: false);

        asked.ShouldBe(0);
        warmed.ShouldBe(1);
    }

    /// <summary>Its phrase is known only once whole, so the cleanup has already started on the first half.</summary>
    [Fact]
    public async Task As_you_speak_a_snippet_said_in_two_phrases_keeps_its_capital()
    {
        var (_, injector, _) = await DictateAsync(["ma", "signature"], Tidy, engine =>
        {
            engine.IncrementalInjection = true;
            engine.SmartJoin = true;
            engine.InsertionPoint = new FakeInsertionPoint(new(1, "signé", false));
            engine.ExpandSnippet = said => said == "ma signature" ? "Le Comité" : null;
        });

        injector.Injected.ShouldBe([" Le Comité"]);
    }

    [Fact]
    public async Task While_you_speak_a_silent_model_holds_up_one_phrase_only()
    {
        var asked = 0;
        var (_, injector, result) = await DictateAsync(["euh un.", "euh il deux.", "euh trois fin."],
            (text, _) =>
            {
                asked++;
                return Task.FromResult(new CleanupOutcome(text, Succeeded: false, Answered: false));
            }, LiveAuto, cleanKey: false);

        asked.ShouldBe(1);
        string.Concat(injector.Injected).ShouldBe("euh un. euh il deux. euh trois fin.");
        result!.CleanupFailed.ShouldBe(true);
        result.RawText.ShouldBeNull();
    }

    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 1)]
    [InlineData(false, false, 0)]
    public async Task The_model_is_woken_at_press_only_when_it_may_be_needed(bool cleanKey, bool auto, int woken)
    {
        var count = 0;
        await DictateAsync(["fin."], Tidy, e =>
        {
            e.AutoCleanup = auto;
            e.WarmCleanup = () => count++;
        }, cleanKey);

        count.ShouldBe(woken);
    }
}
