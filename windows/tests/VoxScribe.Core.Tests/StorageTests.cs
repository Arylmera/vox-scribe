using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// The dictionary's plain-text file format.
/// </summary>
/// <remarks>
/// This format is shared with the macOS build — the same <c>dictionary.txt</c> is meant to
/// work on both — so round-tripping is a compatibility guarantee, not just tidiness.
/// </remarks>
public sealed class DictionaryFileTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"voxscribe-dict-{Guid.NewGuid():N}.txt");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    /// <summary>The engine reads the entries on its own thread while the page edits them.</summary>
    [Fact]
    public void Entries_being_read_do_not_change_under_the_reader()
    {
        var file = new DictionaryFile(_path);
        var kept = DictionaryEntry.Correction("cloud code", "Claude Code");
        file.Add(kept);
        file.Add(DictionaryEntry.Correction("whisper flow", "Wispr Flow"));

        var read = new List<DictionaryEntry>();
        foreach (var entry in file.Entries)
        {
            read.Add(entry);
            file.Add(DictionaryEntry.Correction("a", "b"));
            file.Update(kept with { Write = "changed" });
            file.Remove(kept.Id);
        }

        read.Select(e => e.Write).ShouldBe(["Claude Code", "Wispr Flow"]);
        file.Entries.Count.ShouldBe(3);
    }

    [Fact]
    public void A_hand_edit_made_while_the_app_runs_survives_its_next_change()
    {
        var file = new DictionaryFile(_path);
        var kept = DictionaryEntry.Correction("cloud code", "Claude Code");
        var dropped = DictionaryEntry.Term("Vercel");
        file.Add(kept);
        file.Add(dropped);
        File.AppendAllText(_path, "\n# my own words\nby hand -> kept\nbroken -> \n");

        file.Add(DictionaryEntry.Term("Anthropic"));
        file.Update(kept with { Write = "Claude" });
        file.Remove(dropped.Id);

        File.ReadAllLines(_path)[^6..].ShouldBe(["cloud code -> Claude", "", "# my own words", "by hand -> kept", "broken -> ", "Anthropic"]);
        file.Entries.Select(e => e.ToFileLine()).ShouldBe(["cloud code -> Claude", "by hand -> kept", "Anthropic"]);
        new DictionaryFile(_path).Entries.Select(e => e.Write).ShouldBe(file.Entries.Select(e => e.Write));
    }

    [Fact]
    public void A_line_changed_both_by_hand_and_in_the_app_keeps_both()
    {
        var file = new DictionaryFile(_path);
        var entry = DictionaryEntry.Correction("cloud code", "Claude Code");
        file.Add(entry);
        File.WriteAllText(_path, "cloud code -> Cloud Code");

        file.Update(entry with { Write = "Claude" });

        file.Entries.Select(e => e.Write).ShouldBe(["Cloud Code", "Claude"]);
        File.ReadAllLines(_path).ShouldBe(["cloud code -> Cloud Code", "cloud code -> Claude"]);
    }

    [Fact]
    public void A_rule_turned_off_by_hand_is_still_the_same_rule()
    {
        var file = new DictionaryFile(_path);
        var entry = DictionaryEntry.Correction("cloud code", "Claude Code");
        file.Add(entry);
        File.WriteAllText(_path, "# off: cloud code -> Claude Code");

        file.Update(entry with { IsEnabled = false });

        File.ReadAllLines(_path).ShouldBe(["# off: cloud code -> Claude Code"]);
    }

    [Fact]
    public void An_empty_file_gets_the_explanation()
    {
        File.WriteAllText(_path, "");
        new DictionaryFile(_path).Add(DictionaryEntry.Term("Anthropic"));

        File.ReadAllText(_path).ShouldStartWith("# VoxScribe dictionary");
    }

    /// <summary>An editor or an antivirus: the change waits for it, as the save already does.</summary>
    [Fact]
    public void A_file_held_for_a_moment_is_read_once_it_is_free()
    {
        File.WriteAllText(_path, "Anthropic");
        var held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None);

        AtomicFile.Read(_path, _ => held.Dispose()).ShouldBe("Anthropic");
    }

    [Fact]
    public void A_file_deleted_while_the_app_runs_comes_back_whole()
    {
        var file = new DictionaryFile(_path);
        file.Add(DictionaryEntry.Term("Anthropic"));
        var before = File.ReadAllText(_path);
        File.Delete(_path);

        file.Remove(Guid.NewGuid());

        File.ReadAllText(_path).ShouldBe(before);
        before.ShouldStartWith("# VoxScribe dictionary");
    }

    [Fact]
    public void Parses_terms_corrections_comments_and_disabled_entries()
    {
        var entries = DictionaryFile.Parse("""
            # VoxScribe dictionary
            # a plain comment is ignored

            Anthropic
            cloud code -> Claude Code
            # off: whisper flow -> Wispr Flow
            """);

        entries.Count.ShouldBe(3);

        entries[0].Kind.ShouldBe(EntryKind.Term);
        entries[0].Write.ShouldBe("Anthropic");
        entries[0].IsEnabled.ShouldBeTrue();

        entries[1].Kind.ShouldBe(EntryKind.Correction);
        entries[1].Hear.ShouldBe("cloud code");
        entries[1].Write.ShouldBe("Claude Code");

        // A disabled entry survives as a "# off:" comment rather than vanishing — otherwise
        // switching a rule off would quietly delete it on the next save.
        entries[2].Kind.ShouldBe(EntryKind.Correction);
        entries[2].Hear.ShouldBe("whisper flow");
        entries[2].IsEnabled.ShouldBeFalse();
    }

    [Fact]
    public void Round_trips_through_the_file()
    {
        var file = new DictionaryFile(_path);
        file.Add(DictionaryEntry.Term("Anthropic"));
        file.Add(DictionaryEntry.Correction("cloud code", "Claude Code"));
        file.Add(DictionaryEntry.Correction("whisper flow", "Wispr Flow") with { IsEnabled = false });

        var reopened = new DictionaryFile(_path);

        reopened.Entries.Count.ShouldBe(3);
        reopened.Entries[1].Hear.ShouldBe("cloud code");
        reopened.Entries[2].IsEnabled.ShouldBeFalse();
    }

    [Fact]
    public void Malformed_lines_are_skipped_rather_than_throwing()
    {
        // A hand-edited file will contain mistakes. One bad line must not lose the rest.
        var entries = DictionaryFile.Parse("Anthropic\n -> missing left side\nleft side -> \nVercel");

        entries.Count.ShouldBe(2);
        entries.Select(e => e.Write).ShouldBe(["Anthropic", "Vercel"]);
    }

    [Fact]
    public void Search_matches_both_sides_case_insensitively()
    {
        var file = new DictionaryFile(_path);
        file.Add(DictionaryEntry.Correction("cloud code", "Claude Code"));
        file.Add(DictionaryEntry.Term("Vercel"));

        file.Search("CLAUDE").Count.ShouldBe(1);
        file.Search("cloud").Count.ShouldBe(1);
        file.Search("verc").Count.ShouldBe(1);
        file.Search("").Count.ShouldBe(2);
    }

    [Fact]
    public void Update_and_remove_persist()
    {
        var file = new DictionaryFile(_path);
        var entry = DictionaryEntry.Term("Anthropc");
        file.Add(entry);

        file.Update(entry with { Write = "Anthropic" });
        new DictionaryFile(_path).Entries[0].Write.ShouldBe("Anthropic");

        file.Remove(entry.Id);
        new DictionaryFile(_path).Entries.ShouldBeEmpty();
    }
}

/// <summary>Transcript history persistence.</summary>
public sealed class TranscriptStoreTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"voxscribe-hist-{Guid.NewGuid():N}.jsonl");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private static TranscriptRecord Record(string text) => new()
    {
        At = DateTimeOffset.UtcNow,
        AudioSeconds = 2,
        ProcessingSeconds = 0.2,
        Text = text,
    };

    [Fact]
    public void Records_round_trip_newest_first()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("first"));
        store.Add(Record("second"));

        var reopened = new TranscriptStore(_path);

        reopened.Records.Count.ShouldBe(2);
        reopened.Records[0].Text.ShouldBe("second", "newest first is how the list reads");
    }

    [Fact]
    public void Corrections_survive_the_round_trip()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("Claude Code") with
        {
            Corrections = [new AppliedCorrection("cloud code", "Claude Code", 2)],
        });

        var reopened = new TranscriptStore(_path);
        var corrections = reopened.Records[0].Corrections;

        corrections.ShouldNotBeNull();
        corrections[0].To.ShouldBe("Claude Code");
        corrections[0].Count.ShouldBe(2);
    }

    [Fact]
    public void Raw_text_round_trips_and_old_lines_read_as_null()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("hello world") with { RawText = "helo wrld" });
        File.AppendAllText(_path, """{"Text":"legacy line"}""" + Environment.NewLine);

        var reopened = new TranscriptStore(_path);

        reopened.Records.Single(r => r.Text == "hello world").RawText.ShouldBe("helo wrld");
        reopened.Records.Single(r => r.Text == "legacy line").RawText.ShouldBeNull();
    }

    [Fact]
    public void A_corrupt_line_does_not_destroy_the_rest_of_the_history()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("good one"));

        File.AppendAllText(_path, "{ this is not json" + Environment.NewLine);
        store.Add(Record("good two"));

        var reopened = new TranscriptStore(_path);
        reopened.Records.Count.ShouldBe(2, "one bad line must cost one record, not the file");
    }

    [Fact]
    public void Delete_removes_only_the_named_record_and_persists()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("keep me"));
        store.Add(Record("delete me"));

        var doomed = store.Records.Single(r => r.Text == "delete me");
        store.Remove(doomed.Id);

        new TranscriptStore(_path).Records.Select(r => r.Text).ShouldBe(["keep me"]);
    }

    [Fact]
    public void Appending_after_a_delete_still_reads_back_in_order()
    {
        // Deleting rewrites the file; a later append must not scramble the ordering.
        var store = new TranscriptStore(_path);
        store.Add(Record("one"));
        store.Add(Record("two"));
        store.Remove(store.Records.Single(r => r.Text == "one").Id);
        store.Add(Record("three"));

        new TranscriptStore(_path).Records.Select(r => r.Text).ShouldBe(["three", "two"]);
    }

    [Fact]
    public void Clear_empties_the_file()
    {
        var store = new TranscriptStore(_path);
        store.Add(Record("gone"));
        store.Clear();

        new TranscriptStore(_path).Records.ShouldBeEmpty();
    }
}

/// <summary>Settings persistence.</summary>
public sealed class AppSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"voxscribe-set-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    [Fact]
    public void Defaults_to_right_ctrl_not_right_alt()
    {
        // Right Alt is AltGr on most European layouts; binding push-to-talk there breaks
        // typing @, €, \ and |. This default is a correctness decision, not a preference.
        new AppSettings(_path).Data.PushToTalkKey.ShouldBe(0xA3);
    }

    [Fact]
    public void Settings_round_trip()
    {
        var settings = new AppSettings(_path);
        settings.Update(settings.Data with { PushToTalkKey = 0x7C, KeepHistory = false });

        var reopened = new AppSettings(_path);
        reopened.Data.PushToTalkKey.ShouldBe(0x7C);
        reopened.Data.KeepHistory.ShouldBeFalse();
    }

    [Fact]
    public void Muting_voice_chat_is_off_until_asked_for_and_survives_a_reopen()
    {
        var settings = new AppSettings(_path);
        settings.Data.MuteVoiceChat.ShouldBeFalse();

        settings.Update(settings.Data with { MuteVoiceChat = true });

        new AppSettings(_path).Data.MuteVoiceChat.ShouldBeTrue();
    }

    [Fact]
    public void Dictation_sounds_are_off_until_asked_for_and_survive_a_reopen()
    {
        var settings = new AppSettings(_path);
        settings.Data.DictationSounds.ShouldBeFalse();

        settings.Update(settings.Data with { DictationSounds = true });

        new AppSettings(_path).Data.DictationSounds.ShouldBeTrue();
    }

    [Fact]
    public void A_settings_file_from_before_the_volume_loads_at_the_default()
    {
        File.WriteAllText(_path, "{}");

        var data = new AppSettings(_path).Data;

        data.DictationSoundVolume.ShouldBe(50);
        data.ResolvedDictationSoundVolume.ShouldBe(50);
    }

    [Theory]
    [InlineData(-5, 10)]
    [InlineData(9, 10)]
    [InlineData(10, 10)]
    [InlineData(70, 70)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(400, 100)]
    public void The_sound_volume_stays_in_range_after_a_reopen(int stored, int played)
    {
        var settings = new AppSettings(_path);

        settings.Update(settings.Data with { DictationSoundVolume = stored });

        new AppSettings(_path).Data.ResolvedDictationSoundVolume.ShouldBe(played);
    }

    [Fact]
    public void Corrupt_settings_fall_back_to_defaults_rather_than_failing_to_launch()
    {
        File.WriteAllText(_path, "{ not json at all");

        new AppSettings(_path).Data.PushToTalkKey.ShouldBe(0xA3);
    }

    [Fact]
    public void Anchor_focus_defaults_on_and_round_trips()
    {
        new AppSettings(_path).Data.AnchorFocus.ShouldBeTrue();

        var settings = new AppSettings(_path);
        settings.Update(settings.Data with { AnchorFocus = false });

        new AppSettings(_path).Data.AnchorFocus.ShouldBeFalse();
    }

    [Fact]
    public void Api_keys_round_trip_and_never_sit_in_the_file_in_the_clear_on_windows()
    {
        var settings = new AppSettings(_path);
        settings.Update(settings.Data with { SttApiKey = "sk-secret-123", CleanupApiKey = "sk-other-456" });

        // The app always sees the real keys, wherever it runs.
        var reopened = new AppSettings(_path);
        reopened.Data.SttApiKey.ShouldBe("sk-secret-123");
        reopened.Data.CleanupApiKey.ShouldBe("sk-other-456");

        // On Windows the file holds DPAPI ciphertext; elsewhere there is no DPAPI and the
        // clear value is the documented behaviour.
        if (OperatingSystem.IsWindows())
        {
            var file = File.ReadAllText(_path);
            file.ShouldNotContain("sk-secret-123");
            file.ShouldNotContain("sk-other-456");
            file.ShouldContain("dpapi:");
        }
    }

    [Theory]
    [InlineData("SttApiKey", "CleanupApiKey")]
    [InlineData("CleanupApiKey", "SttApiKey")]
    public void A_plaintext_key_beside_a_protected_one_is_migrated_too(string guarded, string clear)
    {
        var settings = new AppSettings(_path);
        settings.Update(settings.Data with { SttApiKey = "sk-made-up-1", CleanupApiKey = "sk-made-up-2" });
        var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(_path))!;
        file[clear] = "sk-made-up-3";
        File.WriteAllText(_path, file.ToJsonString());

        var reopened = new AppSettings(_path);

        (clear == "SttApiKey" ? reopened.Data.SttApiKey : reopened.Data.CleanupApiKey).ShouldBe("sk-made-up-3");
        (guarded == "SttApiKey" ? reopened.Data.SttApiKey : reopened.Data.CleanupApiKey).ShouldNotBeNull();
        if (OperatingSystem.IsWindows()) File.ReadAllText(_path).ShouldNotContain("sk-made-up-3");
    }

    [Fact]
    public void Plaintext_keys_from_an_old_settings_file_are_migrated_on_load()
    {
        File.WriteAllText(_path, """{ "SttApiKey": "sk-legacy-789" }""");

        var settings = new AppSettings(_path);
        settings.Data.SttApiKey.ShouldBe("sk-legacy-789");

        if (OperatingSystem.IsWindows())
        {
            // Loading alone rewrote the file: the key must not wait for the next Update to
            // leave the clear.
            File.ReadAllText(_path).ShouldNotContain("sk-legacy-789");
        }
    }
}

public sealed class SettingsUpgradeTests
{
    [Fact]
    public void A_settings_file_missing_a_defaulted_setting_loads_its_default()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "AudioDeviceId": "x" }""");

        // The JSON source generator builds init-only properties with an object
        // initializer, so a missing key got default(T) over the `= true` initializer.
        var data = new AppSettings(path).Data;
        data.PushToTalkKey.ShouldBe(0xA3);
        data.SttModel.ShouldBe("stt-mac");
        data.Theme.ShouldBe("paper");
        data.AnchorFocus.ShouldBeTrue();
        data.KeepHistory.ShouldBeTrue();
    }
}
