using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using VoxScribe.App.Controls;
using VoxScribe.App.Design;
using VoxScribe.Core;

namespace VoxScribe.App.Views.Settings;

/// <summary>The chords a user can record.</summary>
internal enum ShortcutSlot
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

/// <summary>The chords, toggle mode and the command target. The recorder buttons belong to the window.</summary>
internal static class ShortcutsSection
{
    /// <summary>What one notch of the sound volume slider moves, in percent.</summary>
    private const int SoundVolumeStep = 10;

    /// <summary>What the Orca chord does, in plain words: which chat it picks is the whole contract.</summary>
    internal const string OrcaNote =
        "Sends the transcript (tidied when a cleanup model is set) to the last Orca chat you "
        + "wrote in. Orca's own workers are never picked. Nothing is typed and no window comes "
        + "forward, so the app you are in — a game — keeps its focus. If that chat is busy, the "
        + "message waits for its current answer. Needs the Vox-Scribe Claude Code plugin "
        + "(CLAUDE tab). Escape unbinds.";

    /// <summary>Builds the section around the window's live chord recorders.</summary>
    /// <param name="settings">The settings the section reads.</param>
    /// <param name="save">Persists a change.</param>
    /// <param name="keys">The window's live chord recorders, one per slot.</param>
    /// <param name="warning">Shown under the raw chord when it is a risky key.</param>
    /// <param name="orcaTarget">
    /// Says which Orca chat the Orca chord sends to now. Asked each time the section is shown,
    /// because the target moves with every prompt you write. Null shows nothing.
    /// </param>
    public static Control Build(
        AppSettings settings, Action<SettingsData> save,
        IReadOnlyDictionary<ShortcutSlot, TransportKey> keys, TextBlock warning,
        Func<Task<string>>? orcaTarget = null)
    {
        var toggle = Panels.Toggle("Toggle mode — press once to start, press again to stop",
            settings.Data.PushToTalkToggle,
            v => save(settings.Data with { PushToTalkToggle = v }));
        var autoStop = AutoStop(settings, save, toggle);
        var sounds = Panels.Toggle("Play a sound when recording starts and stops", settings.Data.DictationSounds,
            v => save(settings.Data with { DictationSounds = v }),
            "A soft low tone, rising at the start and falling at the end.");

        return Panels.Section("SHORTCUTS", new StackPanel
        {
            Spacing = Tokens.Space.Snug,
            Children =
            {
                Panels.Labelled("RAW", keys[ShortcutSlot.Raw]),
                warning,
                Panels.Note("Click, then press the key — or hold several keys together for a "
                    + "combination; releasing them records it. Escape cancels. Every shortcut "
                    + "works the moment it is recorded."),
                Panels.Labelled("CLEANUP", keys[ShortcutSlot.Cleanup]),
                Panels.Note("Records the same way, but sends the transcript through the cleanup "
                    + "model before typing it. The raw shortcut stays raw and fast. Escape on "
                    + "this one unbinds it."),
                Panels.Labelled("UNDO", keys[ShortcutSlot.Undo]),
                Panels.Note("After a dictation has been typed: deletes its text from wherever it "
                    + "landed, one dictation deep. Not bound until you record one. Escape unbinds."),
                Panels.Labelled("CANCEL · FIXED KEY", new TransportKey { Content = "ESC", IsHitTestVisible = false, Focusable = false }),
                Panels.Note("While recording: stops the microphone and types nothing. Outside a "
                    + "recording Escape is left alone, so it keeps its usual meaning everywhere."),
                Panels.Labelled("COMMAND", keys[ShortcutSlot.Command]),
                Panels.Note("Dictate at Claude Code instead of at a text field: the transcript "
                    + "(tidied when a cleanup model is set) goes to the Claude Code session armed in "
                    + "its band, or else to the window set under CLAUDE, and is submitted. Escape unbinds."),
                Panels.Labelled("EDIT", keys[ShortcutSlot.Edit]),
                Panels.Note("Select text anywhere, hold this and say what to do with it — "
                    + "\"translate to English\", \"shorter\", \"fix the typos\". The selection is "
                    + "replaced; Undo puts it back. Uses the cleanup endpoint. Escape unbinds."),
                Panels.Labelled("ORCA", keys[ShortcutSlot.Orca]),
                Panels.Note(OrcaNote),
                OrcaTarget(orcaTarget),
                DoubleTap(settings, save),
                toggle,
                autoStop,
                Panels.Toggle("Mute voice chat while dictating", settings.Data.MuteVoiceChat,
                    v => save(settings.Data with { MuteVoiceChat = v }),
                    "Holds F24 while the microphone records. In Discord, add a Push to Mute keybind "
                    + "and, with its record field open, start a dictation so Discord captures F24."),
                sounds,
                SoundVolume(settings, save, sounds),
            },
        });
    }

    /// <summary>The Orca chord's current target, refreshed whenever the section is shown.</summary>
    private static StackPanel DoubleTap(AppSettings settings, Action<SettingsData> save)
    {
        var choices = new WrapPanel { ItemSpacing = Tokens.Space.Base };
        foreach (var slot in Enum.GetValues<ShortcutSlot>())
        {
            var name = slot.ToString();
            choices.Children.Add(Panels.Toggle(name, settings.Data.DoubleTapShortcuts?.Contains(name) == true, on =>
                save(settings.Data with
                {
                    DoubleTapShortcuts = [.. (settings.Data.DoubleTapShortcuts ?? []).Where(s => s != name), .. on ? [name] : Array.Empty<string>()],
                })));
        }

        return new StackPanel
        {
            Spacing = Tokens.Space.Snug,
            Children =
            {
                Panels.Labelled("DOUBLE TAP", choices),
                Panels.Note("A ticked shortcut needs two quick presses: tap, then press and hold. "
                    + "Handy for a key you also use alone. Another key in between cancels it."),
            },
        };
    }

    private static TextBlock OrcaTarget(Func<Task<string>>? describe)
    {
        var note = Panels.Note(string.Empty);
        note.IsVisible = describe is not null;
        if (describe is null) return note;

        note.AttachedToVisualTree += async (_, _) =>
        {
            note.Text = "Target: looking…";
            note.Text = await describe().ConfigureAwait(true);
        };
        return note;
    }

    /// <summary>How loud the start and stop sounds play. Disabled while they are off.</summary>
    private static StackPanel SoundVolume(AppSettings settings, Action<SettingsData> save, CheckBox sounds)
    {
        var slider = new Slider
        {
            Minimum = SettingsData.MinDictationSoundVolume,
            Maximum = SettingsData.MaxDictationSoundVolume,
            TickFrequency = SoundVolumeStep,
            SmallChange = SoundVolumeStep,
            LargeChange = SoundVolumeStep,
            IsSnapToTickEnabled = true,
            IsEnabled = settings.Data.DictationSounds,
            Value = settings.Data.ResolvedDictationSoundVolume,
        };
        AutomationProperties.SetName(slider, "Sound volume");
        slider.ValueChanged += (_, e) =>
        {
            if ((int)e.NewValue != settings.Data.DictationSoundVolume)
                save(settings.Data with { DictationSoundVolume = (int)e.NewValue });
        };
        sounds.IsCheckedChanged += (_, _) => slider.IsEnabled = sounds.IsChecked ?? false;

        return Panels.Labelled("SOUND VOLUME", slider);
    }

    /// <summary>Off, or 1–10 s of silence that end a toggle dictation. Disabled outside toggle mode.</summary>
    private static StackPanel AutoStop(AppSettings settings, Action<SettingsData> save, CheckBox toggle)
    {
        var choices = Enumerable.Range(0, 11)
            .Select(s => new ComboBoxItem { Content = s == 0 ? "Off" : $"{s} s", Tag = s })
            .ToList();
        var picker = new ComboBox
        {
            ItemsSource = choices,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontFamily = Tokens.Fonts.Grotesque,
            FontSize = Tokens.Fonts.Body,
            IsEnabled = settings.Data.PushToTalkToggle,
            SelectedItem = choices.FirstOrDefault(c => (int)c.Tag! == settings.Data.AutoStopSilenceSeconds) ?? choices[3],
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is ComboBoxItem { Tag: int s } && s != settings.Data.AutoStopSilenceSeconds)
                save(settings.Data with { AutoStopSilenceSeconds = s });
        };
        toggle.IsCheckedChanged += (_, _) => picker.IsEnabled = toggle.IsChecked ?? false;

        return new StackPanel
        {
            Spacing = Tokens.Space.Snug,
            Children =
            {
                Panels.Labelled("STOP AFTER SILENCE", picker),
                Panels.Note("Toggle mode only: once you have spoken, this much silence ends the "
                    + "dictation as a second press would."),
            },
        };
    }
}
