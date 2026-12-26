namespace VoxScribe.Core;

/// <summary>The chords a user can record.</summary>
/// <remarks>The names are saved in <see cref="SettingsData.DoubleTapShortcuts"/>: do not rename one.</remarks>
public enum ShortcutSlot
{
    /// <summary>Types the transcript as heard.</summary>
    Raw,

    /// <summary>Types the transcript after the cleanup model.</summary>
    Cleanup,

    /// <summary>Deletes the last dictation's text.</summary>
    Undo,

    /// <summary>Sends the transcript to the command window and submits it.</summary>
    Command,

    /// <summary>Rewrites the selection as the instruction says.</summary>
    Edit,

    /// <summary>Sends the transcript to the last Orca chat you wrote in, without typing.</summary>
    Orca,
}

/// <summary>Which setting holds each <see cref="ShortcutSlot"/>: the one place that knows.</summary>
public static class ShortcutChords
{
    /// <summary>The chord of <paramref name="slot"/>, empty when it is not bound.</summary>
    public static int[] Chord(this SettingsData data, ShortcutSlot slot)
    {
        ArgumentNullException.ThrowIfNull(data);
        return slot switch
        {
            ShortcutSlot.Raw => data.ResolvedPushToTalkKeys,
            ShortcutSlot.Cleanup => data.CleanupPushToTalkKeys,
            ShortcutSlot.Undo => data.UndoKeys,
            ShortcutSlot.Command => data.CommandKeys,
            ShortcutSlot.Edit => data.EditKeys,
            ShortcutSlot.Orca => data.OrcaKeys,
            _ => throw new ArgumentOutOfRangeException(nameof(slot)),
        } ?? [];
    }

    /// <summary>The settings with <paramref name="slot"/> bound to <paramref name="chord"/>; null unbinds it.</summary>
    public static SettingsData WithChord(this SettingsData data, ShortcutSlot slot, int[]? chord)
    {
        ArgumentNullException.ThrowIfNull(data);
        return slot switch
        {
            // The raw slot cannot be unbound; a null here never happens (Escape cancels).
            ShortcutSlot.Raw => data with { PushToTalkKeys = chord, PushToTalkKey = chord![0] },
            ShortcutSlot.Cleanup => data with { CleanupPushToTalkKeys = chord },
            ShortcutSlot.Undo => data with { UndoKeys = chord },
            ShortcutSlot.Command => data with { CommandKeys = chord },
            ShortcutSlot.Edit => data with { EditKeys = chord },
            ShortcutSlot.Orca => data with { OrcaKeys = chord },
            _ => throw new ArgumentOutOfRangeException(nameof(slot)),
        };
    }

    /// <summary>Whether <paramref name="slot"/> needs two quick presses.</summary>
    public static bool NeedsDoubleTap(this SettingsData data, ShortcutSlot slot)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.DoubleTapShortcuts?.Contains(slot.ToString()) == true;
    }
}
