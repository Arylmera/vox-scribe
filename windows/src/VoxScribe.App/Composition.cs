using VoxScribe.Abstractions;
using VoxScribe.Core;
using VoxScribe.Dictionary;
using VoxScribe.Speech;

namespace VoxScribe.App;

/// <summary>
/// Wires the app together: settings, storage, the platform layer, and the engine.
/// </summary>
/// <remarks>
/// <para>
/// The only place that knows about every layer at once. Views take what they need; nothing
/// else reaches across.
/// </para>
/// <para>
/// The platform implementations are resolved by reflection rather than referenced directly,
/// so <c>VoxScribe.App</c> can target plain <c>net10.0</c> and therefore be built, run and
/// headless-tested on macOS — which is the entire reason Avalonia was chosen over WPF. On any
/// non-Windows machine the lookup simply finds nothing and the app runs with inert stand-ins,
/// which is exactly what a UI test wants.
/// </para>
/// </remarks>
public sealed class Composition : IAsyncDisposable
{
    internal Composition(
        AppSettings settings,
        DictionaryFile dictionary,
        TranscriptStore transcripts,
        DictationEngine? engine,
        bool platformAvailable,
        ITextInjector? injector,
        ReadAloud? readAloud,
        ClaudeBridge? claude,
        FailedDictations? failedDictations = null)
    {
        FailedDictations = failedDictations;
        ReadAloud = readAloud;
        Settings = settings;
        Dictionary = dictionary;
        Transcripts = transcripts;
        Engine = engine;
        IsPlatformAvailable = platformAvailable;
        Injector = injector;
        Claude = claude;
    }

    /// <summary>User preferences.</summary>
    public AppSettings Settings { get; }

    /// <summary>The correction dictionary.</summary>
    public DictionaryFile Dictionary { get; }

    /// <summary>Transcript history.</summary>
    public TranscriptStore Transcripts { get; }

    /// <summary>Audio waiting for a retry, or null when no engine could be built.</summary>
    public FailedDictations? FailedDictations { get; }

    /// <summary>The dictation engine, or null when no platform layer is available.</summary>
    public DictationEngine? Engine { get; }

    /// <summary>The /parle player, or null when no platform layer is available.</summary>
    public ReadAloud? ReadAloud { get; }

    /// <summary>The Claude Code band's bridge, or null when no platform layer is available.</summary>
    public ClaudeBridge? Claude { get; }

    /// <summary>Whether real audio and hotkey support were found.</summary>
    public bool IsPlatformAvailable { get; }

    /// <summary>The text injector the engine types with, or null without a platform layer. Used by "Type again".</summary>
    public ITextInjector? Injector { get; }

    /// <summary>
    /// Whether transcription is possible: a local model on disk, or a remote endpoint
    /// configured — the missing-model banner is wrong on a machine that dictates remotely.
    /// </summary>
    public static bool IsModelInstalled =>
        ParakeetTranscriber.Locate() is not null
        || new AppSettings(AppSettings.DefaultPath).Data.SttEndpoint is { Length: > 0 };

    /// <summary>
    /// Keys held by any of <paramref name="others"/> that strictly contains
    /// <paramref name="chord"/>, minus the chord itself — the keys whose being down means the
    /// user is reaching for the longer shortcut, not this one.
    /// </summary>
    public static int[] Blockers(int[] chord, params int[]?[] others)
    {
        if (chord.Length == 0) return [];

        return [.. others
            .Where(o => o is { Length: > 0 } && o.Length > chord.Length && chord.All(o.Contains))
            .SelectMany(o => o!.Where(k => !chord.Contains(k)))
            .Distinct()];
    }

    /// <summary>An unbound chord is an empty one: the hook exists but can never complete.</summary>
    private static int[] Chord(int[]? keys) => keys is { Length: > 0 } ? keys : [];

    /// <summary>Lets another launch of the app drive this one, or null without an engine.</summary>
    private RemoteControl? Remote { get; init; }

    /// <summary>Transcribes a file into the history; answers what went wrong, or null. Null without a platform layer.</summary>
    public Func<string, Task<string?>>? ImportAudio { get; private init; }

    /// <summary>An hour of 16 kHz floats is 230 MB, and twice that for a moment while it is copied.</summary>
    internal static readonly TimeSpan LongestImport = TimeSpan.FromHours(1);

    /// <summary>Decodes, transcribes and saves one file. Saved even with history off: importing asks for it.</summary>
    internal static async Task<string?> ImportAsync(
        string path, IAudioFileReader files, RecordingTranscription recording, TranscriptStore transcripts)
    {
        try
        {
            return await Task.Run(async () =>
            {
                if (files.Read(path, LongestImport) is not { } samples) return "Not a readable audio file, or longer than an hour";
                if (await recording.TranscribeAsync(DateTimeOffset.Now, samples, CancellationToken.None).ConfigureAwait(false) is not { } record)
                    return "No speech in this file";
                transcripts.Add(record);
                return null;
            }).ConfigureAwait(false);
        }
        catch (TranscriptionFailedException e)
        {
            return $"Transcription failed — {e.Message}";
        }
#pragma warning disable CA1031 // awaited by a click handler, where anything that escapes ends the app
        catch (Exception e)
        {
            Program.LogNotice($"Import failed — {e}");
            return $"Import failed — {e.Message}";
        }
#pragma warning restore CA1031
    }

    /// <summary>Builds the object graph.</summary>
    public static Composition Create()
    {
        var settings = new AppSettings(AppSettings.DefaultPath);

        var dictionary = new DictionaryFile(DictionaryFile.DefaultPath);
        var transcripts = new TranscriptStore(TranscriptStore.DefaultPath);

        var capture = PlatformFactory.CreateAudioCapture(() => settings.Data.AudioDeviceId);
        // Each shortcut can ask for a double tap; off, the wrapper passes everything through.
        IHotkeySource? Tappable(string slot, IHotkeySource? hook) => hook is null ? null
            : new DoubleTapHotkey(hook, () => settings.Data.DoubleTapShortcuts?.Contains(slot) == true);

        var hotkey = Tappable("Raw", PlatformFactory.CreateHotkeySource(settings.Data.ResolvedPushToTalkKeys));
        var injector = PlatformFactory.CreateTextInjector();
        var focusAnchor = PlatformFactory.CreateFocusAnchor();

        DictationEngine? engine = null;
        ReadAloud? readAloud = null;
        ClaudeBridge? claude = null;
        FailedDictations? failedDictations = null;
        RemoteControl? remote = null;
        Func<string, Task<string?>>? importAudio = null;
        var available = capture is not null && hotkey is not null && injector is not null;

        if (available)
        {
            var modelDirectory = settings.Data.ModelDirectory ?? ParakeetTranscriber.Locate();

            // The network layers are built before the engine, so the failure report closes
            // over a slot that is filled once the engine exists. Every failure goes to the
            // crash log for diagnosis and to the engine's Notice for the pill.
            DictationEngine? watching = null;
            void ReportFailure(string message)
            {
                Program.LogNotice(message);
                watching?.ReportNotice(message);
            }

            // A configured remote endpoint wins over the local model: it is an explicit
            // user choice, and the machines that set it deliberately have no local model.
            ITranscriber transcriber = settings.Data.SttEndpoint is { Length: > 0 } endpoint
                // The local model stands in while the gateway is down and is only then in memory.
                // Looked up at each load, so a model downloaded later counts without a restart.
                ? new FallbackTranscriber(
                    new RemoteTranscriber(endpoint, settings.Data.SttModel, settings.Data.SttApiKey, Program.LogNotice),
                    () => (settings.Data.ModelDirectory ?? ParakeetTranscriber.Locate()) is { } local
                        ? new ParakeetTranscriber(local)
                        : null,
                    message => watching?.ReportNotice(message))
                : modelDirectory is not null
                    ? new ParakeetTranscriber(modelDirectory)
                    : new UnavailableTranscriber();

            // Every optional shortcut gets a listener whether or not it is bound yet — an
            // empty chord never fires, and all of them share the one keyboard hook, so an
            // idle listener costs nothing. What it buys is that binding one for the first
            // time works immediately instead of after a restart.
            var cleanupHotkey = Tappable("Cleanup", PlatformFactory.CreateHotkeySource(Chord(settings.Data.CleanupPushToTalkKeys)));
            var undoHotkey = Tappable("Undo", PlatformFactory.CreateHotkeySource(Chord(settings.Data.UndoKeys)));
            var commandHotkey = Tappable("Command", PlatformFactory.CreateHotkeySource(Chord(settings.Data.CommandKeys)));
            var editHotkey = Tappable("Edit", PlatformFactory.CreateHotkeySource(Chord(settings.Data.EditKeys)));
            var orcaHotkey = Tappable("Orca", PlatformFactory.CreateHotkeySource(Chord(settings.Data.OrcaKeys)));

            // Escape throws a dictation away. The hook never swallows keys, so outside a
            // recording Escape still reaches whatever app has it — the engine ignores it.
            const int VkEscape = 0x1B;
            var cancelHotkey = PlatformFactory.CreateHotkeySource(VkEscape);

            // Cue failures go to the log only, like read-aloud below: the stop cue can fail once the pill is idle.
            var player = PlatformFactory.CreateAudioPlayer();

            engine = new DictationEngine(
                capture!, hotkey!, transcriber, injector!,
                () => dictionary.Entries,
                cleanupHotkey: cleanupHotkey,
                focusAnchor: focusAnchor,
                cancelHotkey: cancelHotkey,
                undoHotkey: undoHotkey,
                commandHotkey: commandHotkey,
                editHotkey: editHotkey,
                voiceChat: injector is IKeySender keys
                    ? new VoiceChatMuter(keys, () => settings.Data.MuteVoiceChat, ReportFailure)
                    : null,
                cues: player is not null
                    ? new DictationCues(player, () => settings.Data.DictationSounds,
                        () => settings.Data.ResolvedDictationSoundVolume, Program.LogNotice)
                    : null,
                orcaHotkey: orcaHotkey);

            // Right Shift and Left Shift + Right Shift both satisfy the shorter chord. Each
            // hook is told the keys that belong only to a longer chord containing its own,
            // and stands aside while any of them is held.
            void Rearm()
            {
                (IHotkeySource? Hook, int[] Keys)[] chords =
                [
                    (hotkey, settings.Data.ResolvedPushToTalkKeys),
                    (cleanupHotkey, Chord(settings.Data.CleanupPushToTalkKeys)),
                    (undoHotkey, Chord(settings.Data.UndoKeys)),
                    (commandHotkey, Chord(settings.Data.CommandKeys)),
                    (editHotkey, Chord(settings.Data.EditKeys)),
                    (orcaHotkey, Chord(settings.Data.OrcaKeys)),
                ];

                foreach (var (hook, own) in chords)
                {
                    if (hook is null) continue;
                    PlatformFactory.UpdateHotkeyChord(hook, own);
                    PlatformFactory.UpdateHotkeyBlockers(
                        hook, Blockers(own, [.. chords.Where(c => c.Hook != hook).Select(c => c.Keys)]));
                }
            }

            engine.InsertionPoint = PlatformFactory.CreateInsertionPoint();
            if (hotkey is DoubleTapHotkey { Inner: IKeyActivity activity })
            {
                var typing = engine;
                activity.OtherKeyDown += (_, key) => typing.KeyTyped(key);
            }

            engine.ExpandSnippet = spoken => Snippets.Expand(settings.Data.Snippets, spoken);
            engine.ForegroundTitle = () => settings.Data.Tones is { Count: > 0 } ? PlatformFactory.ForegroundTitle() : null;

            watching = engine;

            // Rebuilt on every settings change, like the chords: the cleaner holds nothing
            // but its endpoint, so swapping it live is free — and "restart to apply" on a
            // field you just typed reads as broken.
            TextCleaner? BuildCleaner() => settings.Data.CleanupEndpoint is { Length: > 0 } cleanupEndpoint
                ? new TextCleaner(cleanupEndpoint, settings.Data.CleanupModel, settings.Data.CleanupApiKey, ReportFailure)
                : null;

            string? Tone() => AppTones.For(settings.Data.Tones, watching?.WindowTitle);

            Func<string, string, CancellationToken, Task<EditOutcome>>? BuildEdit() =>
                settings.Data.CleanupEndpoint is { Length: > 0 } editEndpoint
                    ? new TextEditor(
                        editEndpoint,
                        settings.Data.EditModel is { Length: > 0 } editModel ? editModel : settings.Data.CleanupModel,
                        settings.Data.CleanupApiKey).EditAsync
                    : null;

            // The Orca chord: the plugin hook logs which Orca chat you write in, and the CLI
            // puts the dictation there. No window comes forward, so a game keeps its focus.
            engine.DeliverToOrca = new OrcaChat(OrcaChat.DefaultDirectory, new OrcaCli()).TryDeliverAsync;

            // A freshly recorded shortcut must work right away — "restart to apply" reads
            // as "recording is broken". The hook reads Keys per event, so swapping the
            // array reference live is safe; so is flipping the toggle behaviour.
            var live = engine;
            void Apply()
            {
                Rearm();
                live.ToggleMode = settings.Data.PushToTalkToggle;
                live.AutoStopSilenceSeconds = settings.Data.AutoStopSilenceSeconds;
                live.IncrementalInjection = settings.Data.IncrementalInjection;
                live.SpokenPunctuation = settings.Data.SpokenPunctuation;
                live.AnchorFocus = settings.Data.AnchorFocus;
                live.SmartJoin = settings.Data.SmartJoin;
                live.AutoCleanup = settings.Data.AutoCleanup;
                live.CommandWindowTitle = settings.Data.CommandWindowTitle;
                var cleaner = BuildCleaner();
                live.Cleanup = cleaner is null
                    ? null
                    : (text, cancellationToken) => cleaner.TryCleanAsync(text, Tone(), cancellationToken);
                live.WarmCleanup = cleaner is null ? null : () => _ = cleaner.WarmAsync(Tone());
                live.Edit = BuildEdit();
            }

            Apply();
            settings.Changed += (_, _) => Apply();

            // /parle from Claude Code: read the reply aloud. Settings are read per request,
            // so the toggle applies at once. Any push-to-talk press, or Escape, silences it —
            // the hooks are subscribed directly, so the engine's own behaviour is untouched.
            // Escape is observed, not swallowed: it still reaches the focused app (and
            // interrupts Claude Code if it is still answering).
            if (player is not null)
            {
                readAloud = new ReadAloud(() => settings.Data, player);
                // The log only, not the engine's notice: the pill is hidden while idle, and a
                // notice raised then would eat the next dictation failure's linger. The tray
                // tooltip shows it instead (App).
                readAloud.Failed += (_, message) => Program.LogNotice(message);
                readAloud.Watch(ReadAloud.DefaultDirectory);
                var reader = readAloud;
                foreach (var key in new[] { hotkey, cleanupHotkey, commandHotkey, cancelHotkey, editHotkey, orcaHotkey })
                {
                    if (key is not null) key.Pressed += (_, _) => reader.Stop();
                }
            }

            // The voxscribe plugin's band: an armed Claude Code session takes the command chord's
            // text, and its microphone button drives the same command dictation. Without the
            // plugin no session is ever armed and command mode is exactly what it was.
            claude = new ClaudeBridge(ClaudeBridge.DefaultDirectory);
            var bridge = claude;
            var alert = readAloud;
            engine.DeliverToClaude = async (text, cancellationToken) =>
            {
                var delivery = await bridge.TryDeliverAsync(text, cancellationToken).ConfigureAwait(false);
                if (alert is not null && ReadAloud.IsLost(delivery, settings.Data.Conversation)) _ = alert.AlertAsync();
                return delivery;
            };
            bridge.Accent = () => ($"#{Design.Themes.ActiveVariant.Dark:X6}", $"#{Design.Themes.ActiveVariant.Light:X6}");
            bridge.Conversation = () => settings.Data.Conversation;
            settings.Changed += (_, _) => bridge.Refresh();
            engine.SendEverything = () => settings.Data.Conversation && bridge.HasTarget;

            // Conversation mode: only the armed session is read, and never over a dictation.
            if (readAloud is { } turns)
            {
                turns.AcceptTurn = session => settings.Data.Conversation && live.State == DictationState.Idle && bridge.LiveTarget() == session;
                turns.FollowProgress(() => settings.Data.Conversation ? bridge.LiveTarget() : null, ProgressWatcher.DefaultProjects);
            }
            var shown = engine.State;
            engine.Changed += (_, _) =>
            {
                // Changed fires at buffer rate for the meter; the band only cares about state.
                // Read live.State into a local once: a racing call could otherwise publish a
                // newer or older value than the one just compared against `shown`.
                var s = live.State;
                if (s == shown) return;
                shown = s;
                bridge.PublishStatus(s, live.CommandThisUtterance);
            };
            bridge.Mic += (_, action) =>
            {
                switch (action)
                {
                    case MicAction.Start: live.BeginCommand(); break;
                    case MicAction.Stop: live.EndUtterance(); break;
                    case MicAction.Cancel: _ = live.CancelAsync(); break;
                    case MicAction.Conversation: settings.Update(settings.Data with { Conversation = !settings.Data.Conversation }); break;
                }
            };
            bridge.Start();

            var talking = readAloud;
            remote = new RemoteControl(action =>
            {
                // As the shortcuts do, or the microphone records the voice reading a reply.
                if (action is RemoteAction.Dictate or RemoteAction.Command) talking?.Stop();
                switch (action)
                {
                    case RemoteAction.Dictate when live.State == DictationState.Idle: live.BeginDictation(); break;
                    case RemoteAction.Command when live.State == DictationState.Idle: live.BeginCommand(); break;
                    case RemoteAction.Cancel: _ = live.CancelAsync(); break;
                    default: live.EndUtterance(); break;
                }
            });

            if (PlatformFactory.CreateAudioFileReader() is { } files)
            {
                var recording = new RecordingTranscription(
                    transcriber, () => dictionary.Entries, () => settings.Data.SpokenPunctuation);
                importAudio = path => ImportAsync(path, files, recording, transcripts);
            }

            var failed = failedDictations = new FailedDictations(
                Core.FailedDictations.DefaultDirectory, transcriber,
                () => dictionary.Entries, () => settings.Data.SpokenPunctuation);
            engine.Failed += (_, dictation) =>
            {
                if (settings.Data.KeepHistory && failed.Add(dictation))
                    live.ReportNotice("Transcription failed — audio kept, retry it in History");
            };

            engine.Completed += (_, result) =>
            {
                if (!settings.Data.KeepHistory) return;

                transcripts.Add(new TranscriptRecord
                {
                    At = result.At,
                    AudioSeconds = result.AudioDuration.TotalSeconds,
                    ProcessingSeconds = result.ProcessingTime.TotalSeconds,
                    Text = result.Text,
                    Corrections = result.Corrections.Count > 0 ? result.Corrections : null,
                    RawText = result.RawText,
                    CleanupSeconds = result.CleanupTime?.TotalSeconds,
                    CleanupFailed = result.CleanupFailed,
                    Edited = result.Edited ? true : null,
                });
            };
        }

        return new Composition(settings, dictionary, transcripts, engine, available, injector, readAloud, claude, failedDictations)
        {
            Remote = remote,
            ImportAudio = importAudio,
        };
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        Remote?.Dispose();
        ReadAloud?.Dispose();
        Claude?.Dispose();
        if (Engine is not null) await Engine.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// A transcriber that reports the model is missing rather than throwing.
/// </summary>
/// <remarks>
/// A fresh Windows install has no model, and that has to be a readable message in Settings
/// rather than a crash on first press.
/// </remarks>
internal sealed class UnavailableTranscriber : ITranscriber
{
    public bool IsReady => false;

    public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(false);

    public ValueTask<string> TranscribeAsync(
        ReadOnlyMemory<float> samples,
        IReadOnlyList<string> biasPhrases,
        CancellationToken cancellationToken) => throw new TranscriptionFailedException("no speech model");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
