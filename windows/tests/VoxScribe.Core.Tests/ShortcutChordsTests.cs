using Shouldly;
using VoxScribe.Core;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class ShortcutChordsTests
{
    public static TheoryData<ShortcutSlot> Slots => [.. Enum.GetValues<ShortcutSlot>()];

    /// <summary>A slot that reads or writes a neighbour's setting fails here.</summary>
    [Theory]
    [MemberData(nameof(Slots))]
    public void Binding_a_slot_changes_that_slot_and_no_other(ShortcutSlot slot)
    {
        var before = new SettingsData();

        var after = before.WithChord(slot, [0x70, 0x71]);

        after.Chord(slot).ShouldBe([0x70, 0x71]);
        foreach (var other in Enum.GetValues<ShortcutSlot>().Where(s => s != slot))
            after.Chord(other).ShouldBe(before.Chord(other));
    }

    [Fact]
    public void Each_slot_reads_the_setting_it_always_had()
    {
        var data = new SettingsData
        {
            PushToTalkKeys = [1],
            CleanupPushToTalkKeys = [2],
            UndoKeys = [3],
            CommandKeys = [4],
            EditKeys = [5],
            OrcaKeys = [6],
        };

        Enum.GetValues<ShortcutSlot>().Select(s => data.Chord(s)[0]).ShouldBe([1, 2, 3, 4, 5, 6]);
    }

    [Fact]
    public void Out_of_the_box_only_raw_is_bound_to_right_ctrl()
    {
        var data = new SettingsData();

        data.Chord(ShortcutSlot.Raw).ShouldBe([0xA3]);
        Enum.GetValues<ShortcutSlot>().Where(s => s != ShortcutSlot.Raw).ShouldAllBe(s => data.Chord(s).Length == 0);
    }

    /// <summary>A build without chords reads the single key, so both are written.</summary>
    [Fact]
    public void Binding_raw_also_writes_the_old_single_key() =>
        new SettingsData().WithChord(ShortcutSlot.Raw, [0x72, 0x73]).PushToTalkKey.ShouldBe(0x72);

    /// <summary>The names are in saved settings files.</summary>
    [Fact]
    public void Double_tap_finds_the_saved_names()
    {
        var data = new SettingsData { DoubleTapShortcuts = ["Raw", "Cleanup", "Undo", "Command", "Edit", "Orca"] };

        Enum.GetValues<ShortcutSlot>().ShouldAllBe(s => data.NeedsDoubleTap(s));
        Enum.GetValues<ShortcutSlot>().ShouldAllBe(s => !new SettingsData().NeedsDoubleTap(s));
        (data with { DoubleTapShortcuts = ["Undo"] }).NeedsDoubleTap(ShortcutSlot.Raw).ShouldBeFalse();
    }
}
