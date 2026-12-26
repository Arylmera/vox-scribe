using Shouldly;
using VoxScribe.Core;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>Settings files from before the five themes keep loading.</summary>
public sealed class SettingsMigrationTests
{
    [Fact]
    public void A_void_glass_era_settings_file_still_loads()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "Theme": "deep-field", "AccentColor": "#4FD8E8", "KeepHistory": false }""");
        try
        {
            var data = new AppSettings(path).Data;

            data.KeepHistory.ShouldBeFalse("the rest of the file must survive the retired keys");
            data.Theme.ShouldBe("deep-field", "the raw id is kept; the app resolves unknown ids to Paper");
            data.AccentVariant.ShouldBeNull();
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_fresh_install_is_paper_with_its_first_variant() =>
        new SettingsData().ShouldSatisfyAllConditions(
            d => d.Theme.ShouldBe("paper"),
            d => d.AccentVariant.ShouldBeNull());

    [Fact]
    public void Auto_stop_defaults_to_three_seconds() =>
        new SettingsData().AutoStopSilenceSeconds.ShouldBe(3);

    [Fact]
    public void Edit_is_unbound_and_uses_the_cleanup_model_by_default() =>
        new SettingsData().ShouldSatisfyAllConditions(
            d => d.EditKeys.ShouldBeNull(),
            d => d.EditModel.ShouldBeNull());

    private static string Folder() => Directory.CreateTempSubdirectory("vox-").FullName;

    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.None);

    /// <summary>A change made on the defaults, a list above all, must not replace what the file holds.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_locked_at_launch_win_once_they_can_be_read(bool byAChange)
    {
        var path = Path.Combine(Folder(), "settings.json");
        var first = new AppSettings(path);
        first.Update(first.Data with { CleanupEndpoint = "http://keep.test/v1", CleanupApiKey = "sk-made-up", KeepHistory = false, AutoStopSilenceSeconds = 5, DoubleTapShortcuts = ["Undo"] });
        var before = File.ReadAllText(path);

        AppSettings settings;
        var recovered = 0;
        using (Hold(path))
        {
            settings = new AppSettings(path, _ => { });
            settings.ReadFromFile += (_, _) => recovered++;
            settings.WasRead.ShouldBeFalse();
            settings.Update(settings.Data with { DoubleTapShortcuts = ["Raw"] });
            settings.Recover();
            settings.Data.DoubleTapShortcuts.ShouldBe(["Raw"], "a change still works for now");
        }

        if (byAChange) settings.Update(settings.Data with { AutoStopSilenceSeconds = 7 });
        else settings.Recover();

        File.ReadAllText(path).ShouldBe(before);
        recovered.ShouldBe(1);
        settings.WasRead.ShouldBeTrue();
        settings.Data.CleanupApiKey.ShouldBe("sk-made-up");
        settings.Data.KeepHistory.ShouldBeFalse();
        settings.Data.DoubleTapShortcuts.ShouldBe(["Undo"]);

        settings.Update(settings.Data with { AutoStopSilenceSeconds = 7 });
        var data = new AppSettings(path).Data;
        (data.CleanupEndpoint, data.AutoStopSilenceSeconds).ShouldBe(("http://keep.test/v1", 7));
    }

    [Fact]
    public void Settings_locked_for_a_moment_at_launch_are_read()
    {
        var path = Path.Combine(Folder(), "settings.json");
        File.WriteAllText(path, """{ "CleanupEndpoint": "http://keep.test/v1" }""");
        var held = Hold(path);

        var settings = new AppSettings(path, _ => held.Dispose());

        settings.WasRead.ShouldBeTrue();
        settings.Data.CleanupEndpoint.ShouldBe("http://keep.test/v1");
    }

    [Fact]
    public void A_hand_edit_made_while_the_app_runs_survives_its_next_save()
    {
        var path = Path.Combine(Folder(), "settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { CleanupModel = "first", Snippets = [new Snippet("old", "1"), new Snippet("both", "2")], PushToTalkKeys = [1, 2] });
        var fromFile = 0;
        settings.ReadFromFile += (_, _) => fromFile++;

        var other = new AppSettings(path);
        other.Update(other.Data with { CleanupModel = "by hand", KeepHistory = false, Snippets = [new Snippet("both", "2"), new Snippet("hand", "3")], PushToTalkKeys = [3] });
        settings.Update(settings.Data with { AutoStopSilenceSeconds = 7, KeepHistory = true, Snippets = [.. settings.Data.Snippets!, new Snippet("app", "4")], PushToTalkKeys = [1, 4] });

        fromFile.ShouldBe(1);
        foreach (var data in new[] { settings.Data, new AppSettings(path).Data })
        {
            data.CleanupModel.ShouldBe("by hand");
            data.AutoStopSilenceSeconds.ShouldBe(7);
            data.KeepHistory.ShouldBeFalse("the app did not change it");
            data.Snippets!.Select(s => s.Say).ShouldBe(["both", "hand", "app"]);
            data.PushToTalkKeys.ShouldBe([1, 4], "changed on both sides: the app's, whole");
        }

        settings.Update(settings.Data with { AutoStopSilenceSeconds = 8 });
        fromFile.ShouldBe(1, "its own save is no hand edit");
    }

    [Theory]
    [InlineData("sig", "Sig")]
    [InlineData("e mail", "e-mail")]
    public void A_snippet_changed_on_both_sides_is_the_one_of_the_app(string say, string byHand)
    {
        var path = Path.Combine(Folder(), "settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { Snippets = [new Snippet(say, "A")] });
        var other = new AppSettings(path);
        other.Update(other.Data with { Snippets = [new Snippet(byHand, "B")] });

        settings.Update(settings.Data with { Snippets = [new Snippet(say, "C")] });

        settings.Data.Snippets.ShouldBe([new Snippet(say, "C")]);
    }

    /// <summary>Called by a timer, where anything that escapes ends the app. A folder that is gone refuses the copy.</summary>
    [Fact]
    public void A_damaged_file_that_cannot_be_copied_waits()
    {
        var path = Path.Combine(Folder(), "settings.json");
        File.WriteAllText(path, "{ oops");
        var settings = new AppSettings(path);
        Directory.CreateDirectory(path + ".damaged");

        settings.Recover();

        settings.WasRead.ShouldBeFalse();
        File.ReadAllText(path).ShouldBe("{ oops");
        Directory.Delete(path + ".damaged");
        settings.Recover();
        settings.WasRead.ShouldBeTrue();
    }

    [Fact]
    public void A_mistake_made_by_hand_while_the_app_runs_is_kept_beside()
    {
        var path = Path.Combine(Folder(), "settings.json");
        var settings = new AppSettings(path);
        settings.Update(settings.Data with { CleanupModel = "mine" });
        File.WriteAllText(path, "{ oops");

        settings.Update(settings.Data with { AutoStopSilenceSeconds = 7 });

        File.ReadAllText(path + ".damaged").ShouldBe("{ oops");
        File.Exists(path + ".damaged-2").ShouldBeFalse();
        var data = new AppSettings(path).Data;
        (data.CleanupModel, data.AutoStopSilenceSeconds).ShouldBe(("mine", 7));
    }

    /// <summary>Another Windows account, or a file copied from another PC. The value is made up.</summary>
    [Fact]
    public void A_key_that_cannot_be_decrypted_stays_in_the_file_until_another_is_typed()
    {
        var path = Path.Combine(Folder(), "settings.json");
        File.WriteAllText(path, """{ "SttApiKey": "dpapi:AAAA", "CleanupApiKey": "dpapi:BBBB" }""");

        var settings = new AppSettings(path);
        settings.Data.SttApiKey.ShouldBeNull();
        settings.Update(settings.Data with { KeepHistory = false });

        File.ReadAllText(path).ShouldContain("dpapi:AAAA");
        File.ReadAllText(path).ShouldContain("dpapi:BBBB");

        settings.Update(settings.Data with { SttApiKey = "sk-made-up" });
        File.ReadAllText(path).ShouldNotContain("dpapi:AAAA");
        File.ReadAllText(path).ShouldContain("dpapi:BBBB");
        new AppSettings(path).Data.SttApiKey.ShouldBe("sk-made-up");

        settings.Update(settings.Data with { SttApiKey = null });
        File.ReadAllText(path).ShouldNotContain("dpapi:AAAA");
        new AppSettings(path).Data.SttApiKey.ShouldBeNull();
    }

    /// <summary>One comma missing after a hand edit: the rest of the file is still worth keeping.</summary>
    [Fact]
    public void Damaged_settings_are_kept_beside_before_the_first_save()
    {
        const string damaged = """{ "CleanupEndpoint": "http://keep.test/v1" "KeepHistory": false }""";
        var path = Path.Combine(Folder(), "settings.json");
        File.WriteAllText(path, damaged);

        var settings = new AppSettings(path);
        File.ReadAllText(path).ShouldBe(damaged);
        settings.Update(settings.Data with { AutoStopSilenceSeconds = 7 });

        File.ReadAllText(path + ".damaged").ShouldBe(damaged);

        File.WriteAllText(path, "again");
        settings = new AppSettings(path);
        settings.Update(settings.Data with { AutoStopSilenceSeconds = 7 });
        File.ReadAllText(path + ".damaged").ShouldBe(damaged, "the first copy stays");
        File.ReadAllText(path + ".damaged-2").ShouldBe("again");
        new AppSettings(path).Data.AutoStopSilenceSeconds.ShouldBe(7);
    }

    /// <summary>The generated reader writes 0 to an init property that the file does not name.</summary>
    [Fact]
    public void Auto_stop_keeps_its_default_in_a_file_from_before_it()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, """{ "PushToTalkToggle": true }""");
        try
        {
            new AppSettings(path).Data.AutoStopSilenceSeconds.ShouldBe(3);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Off is 0, not the default — it must be written out, or a restart turns it back on.</summary>
    [Fact]
    public void Auto_stop_off_survives_a_restart()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings(path);
            settings.Update(settings.Data with { AutoStopSilenceSeconds = 0 });

            new AppSettings(path).Data.AutoStopSilenceSeconds.ShouldBe(0);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void The_mascot_is_off_by_default() =>
        new SettingsData().ShouldSatisfyAllConditions(
            d => d.Mascot.ShouldBeNull(),
            d => d.MascotHidden.ShouldBeFalse(),
            d => d.MascotAccent.ShouldBeNull(),
            d => d.MascotX.ShouldBeNull(),
            d => d.MascotY.ShouldBeNull());

    [Fact]
    public void Mascot_settings_survive_a_save()
    {
        var path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings(path);
            settings.Update(settings.Data with
            {
                Mascot = "slime",
                MascotHidden = true,
                MascotAccent = "moss",
                MascotX = 120,
                MascotY = 900,
            });

            new AppSettings(path).Data.ShouldSatisfyAllConditions(
                d => d.Mascot.ShouldBe("slime"),
                d => d.MascotHidden.ShouldBeTrue(),
                d => d.MascotAccent.ShouldBe("moss"),
                d => d.MascotX.ShouldBe(120),
                d => d.MascotY.ShouldBe(900));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
