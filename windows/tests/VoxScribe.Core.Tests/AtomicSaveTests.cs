using System.Text;
using Shouldly;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>
/// Saves replace the file whole: a save that dies leaves the old content, and the bytes on disk
/// are the ones the plain <see cref="File"/> writers produced before saves went through a temp file.
/// </summary>
/// <remarks>
/// A killed process cannot be simulated here, so these tests fail the save instead: a directory
/// takes the temp path. A throwing encoder proves nothing, since <see cref="File.WriteAllText(string, string?, Encoding)"/>
/// encodes before it opens the file.
/// </remarks>
public sealed class AtomicSaveTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"voxscribe-atomic-{Guid.NewGuid():N}");

    public AtomicSaveTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string At(string name) => Path.Combine(_dir, name);

    private static TranscriptRecord Record(string text) => new() { At = DateTimeOffset.UnixEpoch, Text = text };

    private static void ShouldKeepItsBytes(string path, Action save)
    {
        var before = File.ReadAllBytes(path);
        Directory.CreateDirectory(path + ".tmp");

        Should.Throw<UnauthorizedAccessException>(save);

        File.ReadAllBytes(path).ShouldBe(before);
    }

    [Fact]
    public void A_failed_settings_save_leaves_the_old_file()
    {
        var settings = new AppSettings(At("settings.json"));
        settings.Update(settings.Data with { AnchorFocus = false });

        ShouldKeepItsBytes(At("settings.json"), () => settings.Update(settings.Data with { AnchorFocus = true }));
    }

    /// <summary>The change works at once, and the next save that is taken writes it too.</summary>
    [Fact]
    public void A_refused_settings_save_is_told_and_made_up_for()
    {
        var path = At("settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { CleanupModel = "mine" });
        var changed = 0;
        settings.Changed += (_, _) => changed++;

        using (Hold(path))
        {
            settings.TryUpdate(settings.Data with { KeepHistory = false }).ShouldBeFalse();
            settings.Refusal.ShouldNotBeNullOrEmpty();
            settings.Data.KeepHistory.ShouldBeFalse();
            changed.ShouldBe(1);
        }

        settings.TryUpdate(settings.Data with { AutoStopSilenceSeconds = 7 }).ShouldBeTrue();
        settings.Refusal.ShouldBeNull();
        var data = new AppSettings(path).Data;
        (data.CleanupModel, data.KeepHistory, data.AutoStopSilenceSeconds).ShouldBe(("mine", false, 7));
    }

    /// <summary>The key is protected at launch; a refusal there must not stop it.</summary>
    [Fact]
    public void A_clear_key_whose_save_is_refused_does_not_stop_the_launch()
    {
        var path = At("settings.json");
        File.WriteAllText(path, """{ "SttApiKey": "sk-made-up" }""");
        Directory.CreateDirectory(path + ".tmp");

        new AppSettings(path).Data.SttApiKey.ShouldBe("sk-made-up");
    }

    [Fact]
    public void A_failed_dictionary_save_leaves_the_old_file()
    {
        var file = new DictionaryFile(At("dictionary.txt"));
        file.Add(DictionaryEntry.Term("Anthropic"));

        ShouldKeepItsBytes(At("dictionary.txt"), () => file.Add(DictionaryEntry.Term("Vercel")));
    }

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_dictionary_held_at_launch_comes_back_whole(bool byAChange)
    {
        var path = At("dictionary.txt");
        File.WriteAllText(path, "# mine\nAnthropic\n");
        DictionaryFile file;
        var changed = 0;
        using (Hold(path))
        {
            file = new DictionaryFile(path);
            file.Changed += (_, _) => changed++;
            file.WasRead.ShouldBeFalse();
            file.Recover();
            Should.Throw<IOException>(() => file.Add(DictionaryEntry.Term("Lost")));
            file.Entries.ShouldBeEmpty();
        }

        if (byAChange) file.Add(DictionaryEntry.Term("Vercel"));
        else file.Recover();

        file.WasRead.ShouldBeTrue();
        changed.ShouldBe(byAChange ? 2 : 1, "read, then changed");
        file.Entries.Select(e => e.Write).ShouldBe(byAChange ? ["Anthropic", "Vercel"] : ["Anthropic"]);
        File.ReadAllText(path).ShouldStartWith("# mine");
    }

    [Fact]
    public void Lists_held_at_launch_are_shown_even_when_the_first_change_is_refused()
    {
        var (words, history) = (At("dictionary.txt"), At("transcripts.jsonl"));
        File.WriteAllText(words, "Anthropic\n");
        new TranscriptStore(history).Add(Record("old"));
        DictionaryFile file;
        TranscriptStore store;
        using (Hold(words))
        using (Hold(history))
            (file, store) = (new DictionaryFile(words), new TranscriptStore(history));
        var changed = 0;
        store.Changed += (_, _) => changed++;

        ShouldKeepItsBytes(words, () => file.Add(DictionaryEntry.Term("Vercel")));
        ShouldKeepItsBytes(history, store.Clear);

        file.Entries.ShouldHaveSingleItem().Write.ShouldBe("Anthropic");
        store.Records.ShouldHaveSingleItem().Text.ShouldBe("old");
        changed.ShouldBe(1);
    }

    /// <summary>What is dictated while the file is held is shown, and written once it is free.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_history_held_at_launch_comes_back_whole(bool byAChange)
    {
        var path = At("transcripts.jsonl");
        new TranscriptStore(path).Add(Record("old"));
        TranscriptStore store;
        using (Hold(path))
        {
            store = new TranscriptStore(path);
            store.WasRead.ShouldBeFalse();
            store.Add(Record("meanwhile"));
            store.Recover();
            store.Records.Select(r => r.Text).ShouldBe(["meanwhile"]);
            Should.Throw<IOException>(store.Clear);
            store.Records.Count.ShouldBe(1);
        }

        if (byAChange) store.Add(Record("new"));
        else store.Recover();

        string[] expected = byAChange ? ["new", "meanwhile", "old"] : ["meanwhile", "old"];
        store.WasRead.ShouldBeTrue();
        store.Records.Select(r => r.Text).ShouldBe(expected);
        new TranscriptStore(path).Records.Select(r => r.Text).ShouldBe(expected);
    }

    [Fact]
    public void A_failed_transcript_rewrite_leaves_the_old_file()
    {
        var store = new TranscriptStore(At("transcripts.jsonl"));
        store.Add(Record("one"));

        ShouldKeepItsBytes(At("transcripts.jsonl"), store.Clear);
    }

    [Fact]
    public void Settings_bytes_are_unchanged_and_no_temp_file_survives()
    {
        var path = At("settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { AnchorFocus = false });

        File.WriteAllText(At("reference"), File.ReadAllText(path));

        File.ReadAllBytes(path).ShouldBe(File.ReadAllBytes(At("reference")));
        File.Exists(path + ".tmp").ShouldBeFalse();
    }

    [Fact]
    public void Dictionary_bytes_keep_their_byte_order_mark_and_no_temp_file_survives()
    {
        var path = At("dictionary.txt");
        new DictionaryFile(path).Add(DictionaryEntry.Term("Évian"));

        File.WriteAllText(At("reference"), File.ReadAllText(path), Encoding.UTF8);

        File.ReadAllBytes(path).ShouldBe(File.ReadAllBytes(At("reference")));
        File.ReadAllBytes(path).Take(3).ShouldBe(Encoding.UTF8.Preamble.ToArray());
        File.Exists(path + ".tmp").ShouldBeFalse();
    }

    [Fact]
    public void A_transcript_rewrite_ends_every_line_and_no_temp_file_survives()
    {
        var path = At("transcripts.jsonl");
        var store = new TranscriptStore(path);
        store.Add(Record("one"));
        store.Add(Record("two"));
        var gone = Record("three");
        store.Add(gone);

        store.Remove(gone.Id);

        File.WriteAllLines(At("reference"), File.ReadLines(path));
        File.ReadAllBytes(path).ShouldBe(File.ReadAllBytes(At("reference")));
        File.ReadLines(path).Count().ShouldBe(2);
        File.Exists(path + ".tmp").ShouldBeFalse();
    }

    [Fact]
    public void Clearing_the_transcripts_leaves_an_empty_file()
    {
        var path = At("transcripts.jsonl");
        var store = new TranscriptStore(path);
        store.Add(Record("one"));

        store.Clear();

        new FileInfo(path).Length.ShouldBe(0);
    }
}
