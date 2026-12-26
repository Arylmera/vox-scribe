using System.Diagnostics;
using System.Globalization;
using VoxScribe.Abstractions;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>What the engine is doing right now.</summary>
public enum DictationState
{
    /// <summary>Waiting for the hotkey.</summary>
    Idle,

    /// <summary>The key is held; audio is being captured.</summary>
    Recording,

    /// <summary>The key is released; the utterance is being transcribed.</summary>
    Transcribing,
}

/// <summary>One completed dictation.</summary>
/// <param name="At">When the key was released.</param>
/// <param name="AudioDuration">How long the key was held.</param>
/// <param name="ProcessingTime">Release to finished text — the wait actually felt.</param>
/// <param name="Text">The final text, after corrections and any cleanup.</param>
/// <param name="Corrections">Dictionary rules that fired.</param>
/// <param name="RawText">
/// The dictionary-corrected text before the cleanup model rewrote it, or null when no
/// cleanup ran or it changed nothing. Feeds the dictionary suggestions.
/// </param>
/// <param name="CleanupTime">How long the text waited for cleanup after release; null when none ran.</param>
/// <param name="CleanupFailed">
/// True when cleanup fell back to the raw text; null when none ran.
/// </param>
/// <param name="Edited">
/// True when this is an Edit-chord rewrite rather than a dictation. <paramref name="RawText"/>
/// is then the spoken instruction, not a cleanup candidate — the dictionary miner must skip it.
/// </param>
public sealed record DictationResult(
    DateTimeOffset At,
    TimeSpan AudioDuration,
    TimeSpan ProcessingTime,
    string Text,
    IReadOnlyList<AppliedCorrection> Corrections,
    string? RawText = null,
    TimeSpan? CleanupTime = null,
    bool? CleanupFailed = null,
    bool Edited = false);

/// <summary>
/// The whole dictation flow: hotkey down, capture, transcribe as you speak, correct, inject.
/// </summary>
/// <remarks>
/// <para>
/// Deliberately platform-neutral. It targets plain <c>net10.0</c>, so <c>CA1416</c> turns any
/// accidental Windows API call in here into a build error. Everything platform-specific
/// arrives through the four interfaces it is constructed with.
/// </para>
/// <para>
/// That is what makes the interesting behaviour testable without Windows: hand it fakes and
/// the entire path — including segmentation, the correction pass and the "nothing was said"
/// case — runs on any machine, in milliseconds.
/// </para>
/// <para>
/// <b>Transcription overlaps with speech.</b> <see cref="StreamingSegmenter"/> closes a
/// segment at every pause and it goes to the engine immediately, while the user keeps
/// talking. What is left at key release is one tail, so the wait after the key comes up is
/// roughly constant instead of growing with the length of the dictation.
/// </para>
/// </remarks>
public sealed class DictationEngine : IAsyncDisposable
{
    private readonly IAudioCapture _capture;
    private readonly IHotkeySource _hotkey;
    private readonly ITranscriber _transcriber;
    private readonly ITextInjector _injector;
    private readonly IClock _clock;
    private readonly Func<IReadOnlyList<DictionaryEntry>> _dictionary;

    /// <summary>The shortcuts dictation can live without, each with what its press does.</summary>
    private readonly List<(IHotkeySource Key, EventHandler Pressed, bool Holds)> _optional = [];

    private readonly IFocusAnchor? _focusAnchor;
    private readonly VoiceChatMuter? _voiceChat;
    private readonly DictationCues? _cues;

    /// <summary>Set by <see cref="CancelAsync"/>; segments still in flight then stay untyped.</summary>
    private volatile bool _cancelled;

    /// <summary>Set once auto-stop has fired this utterance, so it ends the dictation once.</summary>
    private volatile bool _autoStopped;
    private volatile bool _captureFailed;

    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// Guards the segmenter and the segment chain. Held for microseconds at buffer rate; the
    /// alternative — taking <see cref="_gate"/> per chunk — would put the capture loop behind
    /// the state machine.
    /// </summary>
    private readonly Lock _segments = new();

    private CancellationTokenSource? _recording;
    private StreamingSegmenter? _segmenter;
    private List<Task<Segment>> _queued = [];

    /// <summary>The audio behind <see cref="_queued"/>, kept until every phrase has its text.</summary>
    private List<ReadOnlyMemory<float>> _pieces = [];
    private Task _chain = Task.CompletedTask;
    private DictionaryCorrector? _corrector;
    private IReadOnlyList<string> _bias = [];
    private int _capturedSamples;

    /// <summary>The capture started at press, awaited at release. Null when not anchoring.</summary>
    private Task<IFocusTarget?>? _anchorCapture;

    /// <summary>Fixed at press, like the cleanup flag, so a mid-utterance toggle cannot double-type.</summary>
    private bool _anchoredThisUtterance;

    /// <summary>Where the utterance in progress goes. Chosen at press, kept until the next one.</summary>
    private UtteranceMode _mode;

    /// <summary>
    /// Whether the press that started the utterance left a field worth coming back to. False
    /// for a command, whose target is found at release.
    /// </summary>
    private bool _anchorRequested;

    /// <summary>Current state.</summary>
    public DictationState State { get; private set; } = DictationState.Idle;

    /// <summary>Most recent input level, 0…1. Drives the meter.</summary>
    public float Level { get; private set; }

    /// <summary>
    /// Everything transcribed so far in the utterance in progress, corrected. Empty when
    /// idle. Drives the HUD's live preview.
    /// </summary>
    public string PartialText => _rolling?.Text ?? _heard;

    /// <summary>The words of this utterance as heard, corrected by the dictionary.</summary>
    private volatile string _heard = string.Empty;

    /// <summary>Cleans this utterance while it is spoken; null while it stays as heard.</summary>
    private volatile RollingCleanup? _rolling;

    /// <summary>How much of the clean text is already in the target window.</summary>
    private int _cleanTyped;

    /// <summary>
    /// Exact record of what this engine sent to the injector for the current/last dictation.
    /// </summary>
    public InjectionJournal Journal { get; } = new();

    /// <summary>
    /// The most recent failure worth telling the user about, or empty. Cleared when the next
    /// utterance starts.
    /// </summary>
    /// <remarks>
    /// The engine never sets this itself. The composition wires the network layers' failure callbacks here, because
    /// the HUD watches the engine and nothing else.
    /// </remarks>
    public string Notice { get; private set; } = string.Empty;

    /// <summary>How many notices were published: two in a row can say the same words.</summary>
    public int NoticeCount { get; private set; }

    /// <summary>Publishes <paramref name="notice"/> to whoever is watching the engine.</summary>
    public void ReportNotice(string notice)
    {
        Notice = notice;
        NoticeCount++;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Raised when a dictation completes and produced text.</summary>
    public event EventHandler<DictationResult>? Completed;

    /// <summary>
    /// Raised at release when a phrase could not be transcribed, with the whole utterance's
    /// audio. The phrases that did succeed are still delivered.
    /// </summary>
    public event EventHandler<FailedDictation>? Failed;

    /// <summary>
    /// Raised whenever <see cref="State"/>, <see cref="Level"/> or <see cref="PartialText"/>
    /// changes.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Wires the engine to its platform implementations.</summary>
    /// <param name="capture">Microphone source.</param>
    /// <param name="hotkey">Push-to-talk source.</param>
    /// <param name="transcriber">Speech engine.</param>
    /// <param name="injector">Where finished text goes.</param>
    /// <param name="dictionary">
    /// Read fresh on every utterance rather than captured once, so edits take effect without
    /// a restart.
    /// </param>
    /// <param name="clock">Time source; defaults to the system clock.</param>
    /// <param name="cleanupHotkey">
    /// Optional second shortcut. It records exactly like the first, but its utterance goes
    /// through <see cref="Cleanup"/> before it is typed — one key for raw and fast, one for
    /// tidied. Null leaves a single shortcut, and then nothing is ever cleaned.
    /// </param>
    /// <param name="focusAnchor">
    /// Optional. Remembers the focused field at press so the text can be typed there at
    /// release even if the user has moved on. Null means text goes wherever focus is.
    /// </param>
    /// <param name="cancelHotkey">
    /// Optional. Its press while recording throws the utterance away — see
    /// <see cref="CancelAsync"/>. Ignored in every other state, so the key keeps its
    /// ordinary meaning outside a dictation.
    /// </param>
    /// <param name="undoHotkey">
    /// Optional. Its press while idle runs <see cref="UndoLastDictationAsync"/>.
    /// </param>
    /// <param name="commandHotkey">
    /// Optional third shortcut: records like the others, but the finished text goes to the
    /// window named by <see cref="CommandWindowTitle"/> and is submitted with Return. Tidied
    /// first when <see cref="Cleanup"/> is set.
    /// </param>
    /// <param name="editHotkey">
    /// Optional fourth shortcut: records like the others, but the finished text is an
    /// instruction applied to the current selection — see <see cref="Edit"/> — rather than
    /// text typed anywhere.
    /// </param>
    /// <param name="voiceChat">Optional. Muted for as long as the microphone records.</param>
    /// <param name="cues">Optional. Sounds when recording starts and stops.</param>
    /// <param name="orcaHotkey">
    /// Optional sixth shortcut: records like the others, but the finished text goes to
    /// <see cref="DeliverToOrca"/> — an Orca chat — and nothing is typed or focused. Tidied
    /// first when <see cref="Cleanup"/> is set.
    /// </param>
    public DictationEngine(
        IAudioCapture capture,
        IHotkeySource hotkey,
        ITranscriber transcriber,
        ITextInjector injector,
        Func<IReadOnlyList<DictionaryEntry>> dictionary,
        IClock? clock = null,
        IHotkeySource? cleanupHotkey = null,
        IFocusAnchor? focusAnchor = null,
        IHotkeySource? cancelHotkey = null,
        IHotkeySource? undoHotkey = null,
        IHotkeySource? commandHotkey = null,
        IHotkeySource? editHotkey = null,
        VoiceChatMuter? voiceChat = null,
        DictationCues? cues = null,
        IHotkeySource? orcaHotkey = null)
    {
        _capture = capture;
        _hotkey = hotkey;
        _transcriber = transcriber;
        _injector = injector;
        _dictionary = dictionary;
        _clock = clock ?? SystemClock.Instance;
        _focusAnchor = focusAnchor;
        _voiceChat = voiceChat;
        _cues = cues;

        _hotkey.Pressed += OnPlainPressed;
        _hotkey.Released += OnReleased;

        // A command is tidied when a cleaner exists — what reaches Claude should read well — and
        // it never anchors: the target is found by title at release, not remembered from press.
        // Orca is the same: nothing is typed, Orca puts the text in the chat.
        // An edit is never cleaned (the instruction is not the text) and anchors like a dictation:
        // the selection lives in the window that had focus at press. Whether an endpoint is
        // configured is checked at release, in EditSelectionAsync — not here, so the chord
        // records like any other and the pill is visible when the explanation lands.
        AddOptional(cleanupHotkey, (_, _) => Pressed(UtteranceMode.Dictation, clean: true), holds: true);
        AddOptional(cancelHotkey, (_, _) => _ = CancelAsync(), holds: false);
        AddOptional(undoHotkey, (_, _) => _ = UndoLastDictationAsync(CancellationToken.None), holds: false);
        AddOptional(commandHotkey, (_, _) => Pressed(UtteranceMode.Command, clean: true), holds: true);
        AddOptional(editHotkey, (_, _) => Pressed(UtteranceMode.Edit, clean: false), holds: true);
        AddOptional(orcaHotkey, (_, _) => Pressed(UtteranceMode.Orca, clean: true), holds: true);
    }

    private void AddOptional(IHotkeySource? key, EventHandler pressed, bool holds)
    {
        if (key is null) return;
        key.Pressed += pressed;
        if (holds) key.Released += OnReleased;
        _optional.Add((key, pressed, holds));
    }

    /// <summary>
    /// Title fragment of the window command-mode dictations are sent to. "Claude" by default:
    /// it matches both the desktop app and a terminal tab running Claude Code.
    /// </summary>
    public string CommandWindowTitle { get; set; } = "Claude";

    /// <summary>Whether the utterance in progress is a command-mode one. Drives the badge.</summary>
    public bool CommandThisUtterance => _mode == UtteranceMode.Command;

    /// <summary>Whether the utterance in progress goes to an Orca chat. Drives the badge.</summary>
    public bool OrcaThisUtterance => _mode == UtteranceMode.Orca;

    /// <summary>
    /// Sends a finished Orca-chord dictation to the last Orca chat you wrote in. Null leaves the
    /// chord recording but sending nowhere, with a notice.
    /// </summary>
    public Func<string, CancellationToken, Task<(OrcaDelivery Outcome, string? Error)>>? DeliverToOrca { get; set; }

    /// <summary>
    /// The model load kicked off by <see cref="Start"/>; every segment waits on it before
    /// transcribing. Completed-false until then, so an engine that was never started still
    /// transcribes with whatever the transcriber can do unloaded.
    /// </summary>
    private Task _loading = Task.CompletedTask;

    /// <summary>Ends when the speech model is loaded, or could not be. Never faults.</summary>
    public Task Loading => _loading;

    /// <summary>Arms the hotkey and starts loading the speech model.</summary>
    /// <returns>False if the hook could not be installed.</returns>
    public bool Start()
    {
        _ = _voiceChat?.ClearStuckKey();

        // In the background, because the local model takes seconds to load and this runs on
        // the UI thread. Nothing called LoadAsync at all before this line existed, so the
        // local engine sat unloaded and answered every utterance with an empty string.
        if (!_transcriber.IsReady)
        {
            _loading = Task.Run(async () =>
            {
                try
                {
                    if (!await _transcriber.LoadAsync(CancellationToken.None).ConfigureAwait(false))
                        ReportNotice("Speech model not loaded — check Settings → SPEECH");
                }
                catch (Exception e)
                {
                    ReportNotice($"Speech model failed to load — {e.Message}");
                }
            });
        }

        // The other shortcuts are conveniences: if their hooks fail to install, dictation
        // must still work from the first.
        foreach (var (key, _, _) in _optional) key.Start();
        return _hotkey.Start();
    }

    /// <summary>
    /// Starts a command dictation from the Claude Code band's microphone button. Ignored unless
    /// idle — the engine already refuses a second start.
    /// </summary>
    /// <remarks>Never anchors: the band's own session is the target, found at release.</remarks>
    public void BeginCommand()
    {
        if (State != DictationState.Idle) return;
        Choose(UtteranceMode.Command, clean: true);
        _keyHeld = false;
        _ = BeginAsync();
    }

    /// <summary>
    /// Ends the dictation in progress as a key release would, in either mode: toggle mode ignores
    /// releases, and the band's Envoyer button must still stop. No-op unless recording.
    /// </summary>
    public void EndUtterance() => _ = EndAsync();

    /// <summary>Starts a plain dictation without its shortcut, exactly as the shortcut would.</summary>
    public void BeginDictation()
    {
        if (State != DictationState.Idle) return;
        Choose(UtteranceMode.Dictation, clean: false);
        _keyHeld = false;
        _ = BeginAsync();
    }

    /// <summary>
    /// Hands a finished command to the armed Claude Code session before the window-title path is
    /// tried. Null — no plugin bridge — leaves command mode exactly as it was.
    /// </summary>
    public Func<string, CancellationToken, Task<ClaudeDelivery>>? DeliverToClaude { get; set; }

    /// <summary>
    /// Conversation mode: true turns every dictation into a command, whichever shortcut started
    /// it. Runs on the keyboard hook thread, so it must not touch the disk. An edit stays an edit.
    /// </summary>
    public Func<bool>? SendEverything { get; set; }

    /// <summary>
    /// Rewrites a selection: (selection, instruction) → the edit. Null when no endpoint is
    /// configured, which makes the Edit chord explain itself instead of recording. May throw;
    /// the engine catches whatever it throws and reports it as a notice rather than letting it
    /// escape the fire-and-forget end path.
    /// </summary>
    public Func<string, string, CancellationToken, Task<EditOutcome>>? Edit { get; set; }

    /// <summary>True while the current or last utterance came from the Edit chord.</summary>
    public bool EditThisUtterance => _mode == UtteranceMode.Edit;

    /// <summary>Longest selection an edit will send; past it the edit is refused.</summary>
    public const int MaxEditSelection = 8000;

    // Backspace pacing mirrors the Windows injector's typing cadence (bursts with a
    // small settle gap) so slow target apps don't drop keystrokes.
    private const int BackspaceBurst = 40;
    private const int BackspaceGapMilliseconds = 4;

    /// <summary>
    /// Deletes the last dictation's injected text by sending one backspace per
    /// text element (grapheme — surrogate pairs are one backspace, not two). If that
    /// dictation was an edit applied to a selection, its original text is re-typed.
    /// Only runs while idle; false when there is nothing to undo or a keystroke failed.
    /// </summary>
    public async Task<bool> UndoLastDictationAsync(CancellationToken cancellationToken)
    {
        if (State != DictationState.Idle) return false;

        var text = Journal.InjectedText;
        if (text.Length == 0) return false;
        var replaced = Journal.Replaced;
        _lastTyped = null;

        if (!await BackspaceAsync(text, cancellationToken).ConfigureAwait(false)) return false;
        if (replaced is null) return true;

        // An edit replaced a selection: put it back, then forget, so a second undo does nothing.
        // ponytail: one backspace per grapheme — undoing an 8 000-character edit takes about a
        // second; selecting the result would need a platform selection API.
        var restored = await _injector.InjectAsync(replaced, cancellationToken).ConfigureAwait(false);
        Journal.BeginDictation();
        return restored;
    }

    /// <summary>Takes <paramref name="text"/> back out of the target, one backspace per grapheme.</summary>
    private async Task<bool> BackspaceAsync(string text, CancellationToken cancellationToken)
    {
        // Counted off one by one: when the target refuses a key half way, the next undo must not
        // delete again what is already gone.
        var starts = StringInfo.ParseCombiningCharacters(text);
        for (var i = 0; i < starts.Length; i++)
        {
            if (!await _injector.BackspaceAsync(cancellationToken).ConfigureAwait(false))
                return false;
            var end = i == 0 ? text.Length : starts[^i];
            Journal.Retract(end - starts[^(i + 1)]);

            if ((i + 1) % BackspaceBurst == 0)
                await Task.Delay(BackspaceGapMilliseconds, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>
    /// Throws the utterance in progress away: stops the microphone, drops every segment
    /// still in flight, and takes back whatever incremental mode already typed. Nothing is
    /// reported to <see cref="Completed"/>. No-op unless recording.
    /// </summary>
    public async Task CancelAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State != DictationState.Recording) return;

            _cancelled = true;
            await _recording!.CancelAsync().ConfigureAwait(false);
            Level = 0;
            // Transcribing, not Idle yet: a release arriving now must not start a second
            // end, and the pill keeps showing "working" until the typed text is gone.
            SetState(DictationState.Transcribing);
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            Task<Segment>[] pending;
            lock (_segments)
            {
                _segmenter = null;
                pending = [.. _queued];
                _queued = [];
                _pieces = [];
            }

            // First: a phrase waiting for its cleanup would hold the chain for all of its limit.
            _phrase?.Stop();

            // Segments already past the transcriber may have typed before the flag was
            // seen; wait for the chain so the journal is final before it is replayed.
            await Task.WhenAll(pending).ConfigureAwait(false);
            await StopCleaningAsync().ConfigureAwait(false);

            var typed = Journal.InjectedText;
            if (typed.Length > 0)
            {
                await BackspaceAsync(typed, CancellationToken.None).ConfigureAwait(false);
                _lastTyped = null;
            }

            _heard = string.Empty;
            _rolling = null;
            ReportNotice("Cancelled");
        }
        finally
        {
            _recording?.Dispose();
            _recording = null;
            SetState(DictationState.Idle);
        }
    }

    private void Toggle()
    {
        if (State == DictationState.Idle) _ = BeginAsync();
        else if (State == DictationState.Recording) _ = EndAsync();
    }

    /// <summary>
    /// When true the shortcut toggles: one press starts, the next stops, releases are
    /// ignored. When false (the default) it is hold-to-talk. Safe to flip live.
    /// </summary>
    public bool ToggleMode { get; set; }

    /// <summary>
    /// Toggle mode only: seconds of quiet, after speech was heard, that end the dictation as a
    /// second press would. 0 turns it off. Safe to change live.
    /// </summary>
    public double AutoStopSilenceSeconds { get; set; }

    /// <summary>
    /// When true each segment is typed the moment it is transcribed, so text appears while
    /// the user is still speaking. When false (the default) the whole utterance is typed once
    /// at the end.
    /// </summary>
    /// <remarks>
    /// Off by default because incremental typing follows the caret: move it mid-sentence and
    /// the rest of the dictation lands at the new spot. The live preview in the HUD shows the
    /// same text either way, so the wait disappears in both modes — this only chooses where
    /// the text goes while it is being spoken.
    /// <para>
    /// A cleaned dictation is typed one settled sentence at a time —
    /// see <see cref="TypesCleanSentences"/>.
    /// </para>
    /// </remarks>
    public bool IncrementalInjection { get; set; }

    /// <summary>
    /// When true, spoken punctuation — "virgule", "point", "new line" — becomes the mark
    /// itself, after dictionary correction and before anything is typed or previewed.
    /// Off by default; see <see cref="VoiceCommandProcessor"/>.
    /// </summary>
    public bool SpokenPunctuation { get; set; }

    /// <summary>
    /// Whether to type into the field that had focus at press. Overrides
    /// <see cref="IncrementalInjection"/> for the utterance: phrases are held and typed
    /// together at release, because typing them as they land would send them wherever the
    /// user is clicking at that moment.
    /// </summary>
    public bool AnchorFocus { get; set; }

    /// <summary>Looks at the focused control before typing; null types blind.</summary>
    public IInsertionPoint? InsertionPoint { get; set; }

    /// <summary>
    /// Whether a dictation continues the text in front of the caret: a space where one belongs,
    /// no capital in mid-sentence. See <see cref="TextJoin"/>.
    /// </summary>
    public bool SmartJoin { get; set; }

    /// <summary>
    /// The window the last dictation was typed into, and its text. Stands in for the text before
    /// the caret in apps that do not expose it, until something else may have moved the caret.
    /// </summary>
    // ponytail: a mouse click is not seen, so a click elsewhere in the same window can earn a
    // stray space. A mouse hook would close it.
    private volatile LastTyped? _lastTyped;

    private sealed record LastTyped(long Window, string Text);

    /// <summary>What the start of this utterance follows; read once, before its first characters.</summary>
    private InsertionTarget? _target;

    /// <summary>The text this utterance continues, or null when it is not known.</summary>
    private string? _textBefore;

    private int _keysTyped;

    /// <summary>
    /// Tells the engine a key went down, so the caret may no longer follow the last dictation.
    /// Keys that move no caret are ignored: Shift is half of a two-key shortcut.
    /// </summary>
    /// <param name="key">The Windows virtual-key code.</param>
    public void KeyTyped(int key)
    {
        var movesNothing = key is >= 0x10 and <= 0x14   // Shift, Ctrl, Alt, Pause, Caps Lock
            or >= 0x5B and <= 0x5C                      // Windows
            or >= 0x70 and <= 0x87                      // F1 to F24
            or >= 0xA0 and <= 0xB7;                     // left and right modifiers, volume, media
        if (movesNothing) return;

        Interlocked.Increment(ref _keysTyped);
        _lastTyped = null;
    }

    /// <summary>Reads the target, then types <paramref name="text"/> as a continuation of what is there.</summary>
    /// <param name="text">The dictation, or a snippet's block.</param>
    /// <param name="verbatim">True for a stored block: it may gain a space, never lose a capital.</param>
    private async Task TypeFirstAsync(string text, bool verbatim = false)
    {
        _target = InsertionPoint is { } point
            ? await point.InspectAsync(SmartJoin, CancellationToken.None).ConfigureAwait(false)
            : null;

        // Typed all the same: Windows reports success either way, so only the user can tell.
        if (_target is { Elevated: true })
            ReportNotice("That window runs as administrator — Windows may have blocked the text");

        _textBefore = _target is { } target && SmartJoin
            ? target.TextBefore ?? (_lastTyped is { } last && last.Window == target.Window ? last.Text : null)
            : null;
        await TypeAsync(TextJoin.After(_textBefore, text, verbatim)).ConfigureAwait(false);
    }

    /// <summary>Types and journals. Journalled only when delivered: undo replays the journal as backspaces.</summary>
    private async Task TypeAsync(string text)
    {
        var keys = Volatile.Read(ref _keysTyped);
        if (!await _injector.InjectAsync(text, CancellationToken.None).ConfigureAwait(false)) return;
        Journal.Record(text);

        // A paste takes half a second: Enter pressed meanwhile has already moved the caret.
        _lastTyped = _target is { } target && keys == Volatile.Read(ref _keysTyped) ? new LastTyped(target.Window, text) : null;
    }

    /// <summary>The block to type instead of a dictation that is exactly a snippet's phrase, or null.</summary>
    public Func<string, string?>? ExpandSnippet { get; set; }

    /// <summary>Reads the focused window's title, for the per-window tone.</summary>
    public Func<string?>? ForegroundTitle { get; set; }

    /// <summary>The window that had focus when this utterance began; null for commands.</summary>
    public string? WindowTitle { get; private set; }

    /// <summary>
    /// Whether the utterance in progress is being typed phrase by phrase.
    /// </summary>
    /// <remarks>
    /// The cleanup shortcut overrides the setting rather than being disabled by it. Asking
    /// for a tidied dictation is a per-utterance instruction, and a phrase typed as heard cannot
    /// be repaired in the target window. See <see cref="TypesCleanSentences"/> for what it does then.
    /// </remarks>
    private bool InjectIncrementally => TypesWhileSpeaking && !_cleanThisUtterance;

    /// <summary>
    /// The same preference for a dictation being cleaned: each sentence is typed once it is settled,
    /// because text in the target window is never taken back to be improved.
    /// </summary>
    private bool TypesCleanSentences => TypesWhileSpeaking && _cleanThisUtterance && _rolling is not null;

    private bool TypesWhileSpeaking => IncrementalInjection && _mode == UtteranceMode.Dictation && !_anchoredThisUtterance;

    /// <summary>Whether a raw dictation may turn into a cleaned one. Not once its phrases are typed as they land.</summary>
    private bool CleansOnItsOwn => AutoCleanup && _mode == UtteranceMode.Dictation && !TypesWhileSpeaking;

    /// <summary>Wakes the cleanup model at press; null when there is none.</summary>
    public Action? WarmCleanup { get; set; }

    /// <summary>Hands the phrase just heard to the cleanup running beside the recording, if this utterance wants one.</summary>
    private void CleanPhrase(string phrase)
    {
        if (_rolling is { } running)
        {
            running.Add(phrase);
            return;
        }

        // A stored block goes out exactly as written, so the model never sees its phrase.
        if (Cleanup is not { } cleanup || EditThisUtterance || ExpandSnippet?.Invoke(_heard) is not null) return;

        // Decided on the words, so the badge turns to CLEAN only now.
        if (!_cleanThisUtterance && CleansOnItsOwn && SpokenText.NeedsCleanup(_heard)) _cleanThisUtterance = true;
        if (!_cleanThisUtterance) return;

        var rolling = new RollingCleanup(cleanup, ShowCleanAsync);
        _rolling = rolling;
        rolling.Add(_heard);
    }

    private async Task ShowCleanAsync()
    {
        try
        {
            if (TypesCleanSentences && !_cancelled) await TypeCleanAsync(_rolling!.Settled.TrimEnd()).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // As for a raw phrase: one that could not be typed must not stop the ones behind it.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Types what <paramref name="text"/> has beyond the clean text already in the window.</summary>
    private async Task TypeCleanAsync(string text)
    {
        if (text.Length <= _cleanTyped) return;

        var rest = text[_cleanTyped..];
        var first = _cleanTyped == 0;
        _cleanTyped = text.Length;
        await (first ? TypeFirstAsync(rest) : TypeAsync(rest)).ConfigureAwait(false);
    }

    private Task StopCleaningAsync()
    {
        _rolling?.Stop();
        return _rolling?.FinishAsync() ?? Task.CompletedTask;
    }

    /// <summary>
    /// How long after it was said a phrase typed while the user speaks may still wait for its cleanup.
    /// Counted from then, not from its turn, so waits do not add up from one phrase to the next.
    /// </summary>
    public TimeSpan PhraseLimit { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Cleans one raw phrase before it is typed as it lands; null when none ran.</summary>
    private volatile RollingCleanup? _phrase;

    /// <summary>Whether a phrase typed as it landed stayed as heard for want of an answer or a good one; null when none needed one.</summary>
    private bool? _phraseFailed;

    /// <summary>
    /// The repair of a raw phrase that <see cref="AutoCleanup"/> picks in <i>as you speak</i> mode, or
    /// the phrase itself. Any other phrase is typed with no wait.
    /// </summary>
    private async Task<string> CleanBeforeTypingAsync(string phrase, long saidAt)
    {
        // A model that did not answer holds up one phrase, not each one after it.
        if (!AutoCleanup || Cleanup is not { } cleanup || _mode != UtteranceMode.Dictation || _phrase is { Unanswered: true }
            || !SpokenText.NeedsCleanup(phrase) || ExpandSnippet?.Invoke(_heard) is not null) return phrase;

        var left = PhraseLimit - Stopwatch.GetElapsedTime(saidAt);

        // Less than a third is no fair chance: a miss would look like a dead model, and end cleanup for the dictation.
        if (left < PhraseLimit / 3)
        {
            _phraseFailed = true;
            return phrase;
        }

        var cleaning = new RollingCleanup(cleanup, limit: left);
        _phrase = cleaning;
        if (_cancelled) return phrase;

        cleaning.Add(phrase);
        await cleaning.FinishAsync().ConfigureAwait(false);
        var hides = SpokenText.HidesACorrection(phrase, cleaning.Text);
        _phraseFailed = _phraseFailed is true || cleaning.Failed || hides;
        return hides ? phrase : cleaning.Text;
    }

    /// <summary>
    /// Optional repair pass, run beside the recording on each phrase with the sentence before it
    /// (alone for a raw phrase typed as it lands), and once more on the whole text for a list. Null leaves the transcript exactly as the engine produced it.
    /// </summary>
    /// <remarks>
    /// A delegate rather than an interface: there is one implementation
    /// (<see cref="TextCleaner"/>), and the dictionary is already passed in as a
    /// <see cref="Func{TResult}"/> for the same reason. It must never throw — the whole point
    /// of the pass is that a dead gateway costs nothing.
    /// </remarks>
    public Func<string, CancellationToken, Task<CleanupOutcome>>? Cleanup { get; set; }

    /// <summary>
    /// Whether a raw dictation goes through <see cref="Cleanup"/> on its own when
    /// <see cref="SpokenText.NeedsCleanup"/> finds something to fix. Off by default: raw means as heard.
    /// </summary>
    public bool AutoCleanup { get; set; }

    /// <summary>
    /// True when the utterance being recorded was started by the cleanup shortcut, or picked by
    /// <see cref="AutoCleanup"/> at release, and must therefore go through <see cref="Cleanup"/> before it is typed.
    /// </summary>
    /// <remarks>
    /// Set on press rather than read on release: the choice belongs to the key the user
    /// actually held, and rebinding or reconfiguring mid-utterance must not change it.
    /// </remarks>
    private bool _cleanThisUtterance;

    /// <summary>
    /// Whether the utterance in progress will actually be tidied before it is typed.
    /// </summary>
    /// <remarks>
    /// Reports the outcome, not the intention: pressing the cleanup shortcut with no endpoint
    /// configured changes nothing about the text — and a badge that promised otherwise would be
    /// lying at the one moment the user is looking at it.
    /// </remarks>
    public bool CleaningThisUtterance =>
        _cleanThisUtterance && Cleanup is not null;

    private void OnPlainPressed(object? sender, EventArgs e) => Pressed(UtteranceMode.Dictation, clean: false);

    /// <summary>
    /// Chooses the mode, then runs the shared press path.
    /// </summary>
    /// <remarks>
    /// Only an idle engine takes a new mode. In toggle mode the second press is a stop, not a
    /// re-choice, and with two chords that share a key both hooks can fire for one gesture —
    /// letting either flip the mode mid-utterance would mean phrases already typed
    /// incrementally and then typed again, whole, at the end.
    /// </remarks>
    private void Pressed(UtteranceMode mode, bool clean)
    {
        if (State == DictationState.Idle)
        {
            Choose(mode, clean);
            _keyHeld = true;
        }

        if (ToggleMode) Toggle();
        else _ = BeginAsync();
    }

    /// <summary>Whether a shortcut started this utterance, rather than the band or the command line.</summary>
    private volatile bool _keyHeld;

    private void Choose(UtteranceMode mode, bool clean)
    {
        // Conversation mode claims every dictation, but not the chords that name their own target.
        if (mode == UtteranceMode.Dictation && SendEverything?.Invoke() == true) mode = UtteranceMode.Command;
        _mode = mode;
        _cleanThisUtterance = clean;
        _anchorRequested = mode is UtteranceMode.Dictation or UtteranceMode.Edit;
    }

    private void OnReleased(object? sender, EventArgs e)
    {
        // In toggle mode the release of the starting press must not stop the recording.
        if (!ToggleMode) _ = EndAsync();
    }

    private async Task BeginAsync()
    {
        CancellationToken recording;
        Task muted;

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State != DictationState.Idle) return;

            var entries = _dictionary();
            _corrector = new DictionaryCorrector(entries);
            _bias = DictionaryCorrector.BiasPhrases(entries);

            lock (_segments)
            {
                _segmenter = new StreamingSegmenter();
                _queued = [];
                _pieces = [];
                _chain = Task.CompletedTask;
            }

            // Started, not awaited: capture must never delay the first audio chunk. It is
            // collected at release, just before typing.
            _anchoredThisUtterance = AnchorFocus && _anchorRequested && _focusAnchor is not null;
            _anchorCapture = _anchoredThisUtterance
                ? _focusAnchor!.CaptureAsync(CancellationToken.None).AsTask()
                : null;

            // At press, like the anchor: that is the window the words are meant for.
            WindowTitle = CommandThisUtterance || OrcaThisUtterance ? null : ForegroundTitle?.Invoke();

            _capturedSamples = 0;
            _zeroSamples = 0;
            _cancelled = false;
            _autoStopped = false;
            _captureFailed = false;
            _heard = string.Empty;
            _rolling = null;
            _phrase = null;
            _phraseFailed = null;
            _cleanTyped = 0;
            Notice = string.Empty;
            Journal.BeginDictation();
            if (Cleanup is not null && !EditThisUtterance && (_cleanThisUtterance || (AutoCleanup && _mode == UtteranceMode.Dictation))) WarmCleanup?.Invoke();
            _recording = new CancellationTokenSource();
            recording = _recording.Token;

            // Queued, not awaited, so the state machine moves exactly as it does with the
            // setting off: two chords firing for one gesture must still see Recording here.
            muted = _voiceChat?.Mute() ?? Task.CompletedTask;
            _cues?.Start();
            SetState(DictationState.Recording);
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            // The key is down before the first sample. A quick tap can end the utterance
            // during this wait, and then there is nothing left to open the microphone for.
            await muted.ConfigureAwait(false);
            recording.ThrowIfCancellationRequested();

            await foreach (var chunk in _capture.CaptureAsync(recording).ConfigureAwait(false))
            {
                // Stop consuming the moment recording ends. Cancellation is cooperative, so
                // chunks already queued still arrive after EndAsync has moved on — and
                // without this guard one of them sets Level back to a reading that has
                // already been zeroed.
                if (State != DictationState.Recording) break;

                _capturedSamples += chunk.Samples.Length;
                DetectBlockedMicrophone(chunk);

                // Copied by the segmenter, not referenced: capture implementations are
                // entitled to reuse their buffer the moment this returns.
                bool quietLongEnough;
                lock (_segments)
                {
                    if (_segmenter?.Accept(chunk) is { Length: > 0 } closed) Queue(closed);

                    quietLongEnough = ToggleMode
                        && AutoStopSilenceSeconds > 0
                        && _segmenter is { HeardSpeech: true } s
                        && s.TrailingQuietSeconds >= AutoStopSilenceSeconds;
                }

                // As if the toggle key were pressed again; the State guard above then ends the loop.
                if (quietLongEnough && !_autoStopped)
                {
                    _autoStopped = true;
                    _ = EndAsync();
                }

                Level = chunk.Rms();
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal: the key was released.
        }
#pragma warning disable CA1031 // whatever the driver throws, the user must learn that nothing is being heard
        catch (Exception e) when (!recording.IsCancellationRequested)
        {
            _captureFailed = true;
            ReportNotice(_capturedSamples == 0
                ? $"The microphone did not open — check Settings → SPEECH ({e.Message})"
                : $"The microphone stopped — {e.Message}");

            // No release will come in toggle mode, nor from the band or --dictate: end here, or the user
            // goes on talking to nothing.
            if (ToggleMode || !_keyHeld) _ = EndAsync();
        }
#pragma warning restore CA1031
        finally
        {
            // Capture failed or ended by itself: nothing cancelled it, so nothing else will
            // lift the key. A cancelled loop must not: it can finish after the next press.
            if (!recording.IsCancellationRequested) _ = _voiceChat?.Unmute();

            // Authoritative: this runs only once the capture loop has genuinely finished, so
            // nothing can raise the level afterwards and leave the meter stuck.
            Level = 0;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task EndAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (State != DictationState.Recording) return;

            await _recording!.CancelAsync().ConfigureAwait(false);
            Level = 0;
            SetState(DictationState.Transcribing);
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            await ProcessAsync().ConfigureAwait(false);
        }
        finally
        {
            _recording?.Dispose();
            _recording = null;
            SetState(DictationState.Idle);
        }
    }

    /// <summary>Flushes the tail, waits for every segment, then reports and injects.</summary>
    private async Task ProcessAsync()
    {
        // Measured from key release, because that is the wait the user actually feels — and
        // with segments already in flight it is now roughly the length of the tail, not of
        // the whole recording.
        var releasedAt = _clock.Now;

        Task<Segment>[] pending;
        List<ReadOnlyMemory<float>> pieces;
        lock (_segments)
        {
            if (_segmenter?.Flush() is { Length: > 0 } tail) Queue(tail);
            _segmenter = null;
            pending = [.. _queued];
            _queued = [];
            pieces = _pieces;
            _pieces = [];
        }

        // Never faults: every segment task swallows its own failure.
        var segments = await Task.WhenAll(pending).ConfigureAwait(false);

        if (segments.Any(s => s.Lost)) ReportLostAudio(pieces, releasedAt);

        var spoken = segments.Where(s => s.Text.Length > 0).ToArray();
        if (spoken.Length == 0)
        {
            // Nothing passed the speech floor: say so, or a turned-down microphone looks like a
            // broken app. One that is muted (exact zeros) or that failed has already been reported.
            if (pending.Length == 0 && !_captureFailed && _zeroSamples >= 0 && _capturedSamples >= BlockedMicrophoneSeconds * AudioChunk.SampleRate)
                ReportNotice($"Heard nothing from {_capture.DeviceName ?? "the microphone"} — is it the right one, and loud enough?");
            return;
        }

        var text = PhraseText.Join(spoken.Select(s => s.Text));

        if (EditThisUtterance)
        {
            await EditSelectionAsync(text, releasedAt).ConfigureAwait(false);
            return;
        }

        // A stored block goes out exactly as written, so the cleanup model never sees it.
        var snippet = ExpandSnippet?.Invoke(text);
        text = snippet ?? text;

        // Before Completed, so the history keeps what was actually typed.
        if (snippet is not null) await StopCleaningAsync().ConfigureAwait(false);
        var cleaned = snippet is null
            ? await FinishCleanupAsync(text, spoken).ConfigureAwait(false)
            : new Cleaned(text);
        text = cleaned.Text;

        var result = new DictationResult(
            At: releasedAt,
            AudioDuration: TimeSpan.FromSeconds((double)_capturedSamples / AudioChunk.SampleRate),
            ProcessingTime: _clock.Now - releasedAt,
            Text: text,
            Corrections: [.. spoken.SelectMany(s => s.Corrections)],
            RawText: cleaned.RawText,
            CleanupTime: cleaned.Time,
            CleanupFailed: cleaned.Failed);

        var unsaved = Complete(result);
        var noticed = Notice;

        await DeliverAsync(text, isSnippet: snippet is not null).ConfigureAwait(false);
        ReportUnsaved(unsaved, noticed);
    }

    /// <summary>Raises <see cref="Completed"/>; answers why the history could not be saved, or null. A full disk must not cost the text.</summary>
    private Exception? Complete(DictationResult result)
    {
#pragma warning disable CA1031 // the text still has to be typed, whatever a listener throws
        try
        {
            Completed?.Invoke(this, result);
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
#pragma warning restore CA1031
    }

    /// <summary>After the text went out, and only if that raised no notice of its own: a text that is nowhere matters more.</summary>
    private void ReportUnsaved(Exception? unsaved, string noticed)
    {
        if (unsaved is not null && Notice == noticed) ReportNotice($"Not saved in History — {unsaved.Message}");
    }

    /// <summary>Sends the finished text where this dictation goes, or only what is not typed yet.</summary>
    private async Task DeliverAsync(string text, bool isSnippet)
    {
        // In incremental mode every segment was typed as it landed, so there is nothing left
        // to type — injecting here would double the whole utterance.
        if (InjectIncrementally || (isSnippet && _cleanTyped > 0))
        {
            // The phrase itself was typed as it landed: take it back, then type its block.
            if (!isSnippet || !await BackspaceAsync(Journal.InjectedText, CancellationToken.None).ConfigureAwait(false)) return;
            _lastTyped = null;

            // What stood before the phrase, not a new reading: the app may not have deleted it yet.
            await TypeAsync(TextJoin.After(_textBefore, text, verbatim: true)).ConfigureAwait(false);
            return;
        }

        if (TypesCleanSentences && !isSnippet)
        {
            await TypeCleanAsync(text).ConfigureAwait(false);
            return;
        }

        if (CommandThisUtterance)
        {
            await SendCommandAsync(text).ConfigureAwait(false);
            return;
        }

        if (OrcaThisUtterance)
        {
            await SendToOrcaAsync(text).ConfigureAwait(false);
            return;
        }

        await RestoreAnchorAsync().ConfigureAwait(false);

        await TypeFirstAsync(text, verbatim: isSnippet).ConfigureAwait(false);
    }

    /// <summary>Hands over the whole recording, not only the lost phrase, so a retry reads it as one dictation.</summary>
    private void ReportLostAudio(List<ReadOnlyMemory<float>> pieces, DateTimeOffset releasedAt)
    {
        var samples = new float[pieces.Sum(p => p.Length)];
        var at = 0;
        foreach (var piece in pieces)
        {
            piece.CopyTo(samples.AsMemory(at));
            at += piece.Length;
        }

        Failed?.Invoke(this, new FailedDictation(releasedAt, samples));
    }

    /// <summary>
    /// The dictation as it goes out: improved by the cleanup that ran beside the recording, or as
    /// its phrases were typed, or untouched when no cleanup ran.
    /// </summary>
    private async Task<Cleaned> FinishCleanupAsync(string text, Segment[] spoken)
    {
        if (_rolling is not { } rolling)
        {
            return _phraseFailed is { } failed
                ? new Cleaned(text, RawIfChanged(PhraseText.Join(spoken.Select(s => s.AsHeard)), text), Failed: failed)
                : new Cleaned(text);
        }

        var beforeCleanup = text;
        var startedAt = _clock.Now;

        // Most phrases are done by now. What is left is the last one, however long the dictation.
        await rolling.FinishAsync().ConfigureAwait(false);
        var cleanupFailed = rolling.Failed;
        text = rolling.Failed ? rolling.Text : rolling.Text.TrimEnd();

        if (spoken.Length > 1 && _cleanTyped == 0 && !rolling.Unanswered
            && SpokenText.NeedsWholeLayout(beforeCleanup, text) && Cleanup is { } cleanup
            && await cleanup(beforeCleanup, CancellationToken.None).ConfigureAwait(false) is { Succeeded: true } whole)
        {
            cleanupFailed = false;
            text = whole.Text;
        }

        var cleanupTime = _clock.Now - startedAt;
        return new Cleaned(text, RawIfChanged(beforeCleanup, text), cleanupTime, cleanupFailed);
    }

    /// <summary>Only a rewrite is worth keeping: identical raw text is noise for the miner.</summary>
    private static string? RawIfChanged(string raw, string text) =>
        string.Equals(text, raw, StringComparison.Ordinal) ? null : raw;

    /// <summary>
    /// Copies the selection, applies <paramref name="instruction"/> to it and types the result
    /// over it. Every refusal is a notice and types nothing: there is no "raw" fallback for an
    /// edit, and the selection must be left as it was.
    /// </summary>
    private async Task EditSelectionAsync(string instruction, DateTimeOffset releasedAt)
    {
        if (Edit is not { } edit)
        {
            ReportNotice("Set a cleanup endpoint to edit by voice");
            return;
        }

        await RestoreAnchorAsync().ConfigureAwait(false);

        var selection = await _injector.CopySelectionAsync(CancellationToken.None).ConfigureAwait(false);
        if (string.IsNullOrEmpty(selection))
        {
            ReportNotice("Nothing selected");
            return;
        }

        if (selection.Length > MaxEditSelection)
        {
            ReportNotice("Selection too long");
            return;
        }

        var startedAt = _clock.Now;
        EditOutcome outcome;
#pragma warning disable CA1031 // the edit endpoint must never take the fire-and-forget end path down
        try
        {
            outcome = await edit(selection, instruction, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            ReportNotice($"Edit failed — {e.Message}");
            return;
        }
#pragma warning restore CA1031
        var took = _clock.Now - startedAt;

        if (outcome.Text is not { } edited)
        {
            ReportNotice($"Edit failed — {outcome.Failure ?? "no answer"}");
            return;
        }

        var unsaved = Complete(new DictationResult(
            At: releasedAt,
            AudioDuration: TimeSpan.FromSeconds((double)_capturedSamples / AudioChunk.SampleRate),
            ProcessingTime: _clock.Now - releasedAt,
            Text: edited,
            // Empty, not the instruction's own corrections: the dictionary runs on what was
            // spoken, and the edit's text is the model's rewrite, not a transcription of it.
            Corrections: [],
            RawText: instruction,
            CleanupTime: took,
            CleanupFailed: false,
            Edited: true));

        // The model call can take up to 30 seconds; the user may have switched windows while
        // it ran, so the field anchored at press is restored again, right before the paste.
        await RestoreAnchorAsync().ConfigureAwait(false);

        if (await _injector.InjectAsync(edited, CancellationToken.None).ConfigureAwait(false))
            Journal.Record(edited, replaced: selection);
        _lastTyped = null;
        ReportUnsaved(unsaved, Notice);
    }

    /// <summary>
    /// Brings the field anchored at press back to the foreground. A failed restore is
    /// deliberate silence: the fallback is to type where focus is now, which is what the app
    /// always did.
    /// </summary>
    private async Task RestoreAnchorAsync()
    {
        if (_anchorCapture is { } capture && await capture.ConfigureAwait(false) is { } target)
            await target.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Brings the command window forward, if there is one. Never types.</summary>
    public async Task ShowCommandWindowAsync()
    {
        if (_focusAnchor is null) return;
        if (await _focusAnchor.FindAsync(CommandWindowTitle, CancellationToken.None).ConfigureAwait(false) is { } target)
            await target.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Types <paramref name="text"/> into the command target and submits it. If the window is
    /// not there, or will not come forward, nothing is typed anywhere: a prompt meant for
    /// Claude landing in a spreadsheet is worse than a dictation lost to a notice.
    /// </summary>
    private async Task SendCommandAsync(string text)
    {
        if (DeliverToClaude is { } deliver)
        {
            ClaudeDelivery outcome;
#pragma warning disable CA1031 // any failure of the bridge must stay inside Vox-Scribe
            try
            {
                outcome = await deliver(text, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The outbox may already be written: typing as well could send it twice.
                outcome = ClaudeDelivery.NotAcknowledged;
            }
#pragma warning restore CA1031

            // Not journalled when delivered: undo backspaces into the focused window, and this
            // text was submitted in Claude Code, never typed there.
            if (outcome == ClaudeDelivery.Delivered) return;
            if (outcome == ClaudeDelivery.NotAcknowledged)
            {
                ReportNotice("Claude Code did not take the command — command not sent");
                return;
            }
        }

        var target = _focusAnchor is null
            ? null
            : await _focusAnchor.FindAsync(CommandWindowTitle, CancellationToken.None).ConfigureAwait(false);

        // Two notices, not one: which of the two failed is the whole diagnosis.
        if (target is null)
        {
            ReportNotice($"No window titled “{CommandWindowTitle}” — command not sent");
            return;
        }

        if (!await target.RestoreAsync(CancellationToken.None).ConfigureAwait(false))
        {
            ReportNotice($"Window “{CommandWindowTitle}” would not come forward — command not sent");
            return;
        }

        if (!await _injector.InjectAsync(text, CancellationToken.None).ConfigureAwait(false)) return;

        Journal.Record(text);
        _lastTyped = null;
        await _injector.EnterAsync(CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>
    /// Hands <paramref name="text"/> to the last Orca chat you wrote in. Nothing is typed and no
    /// window comes forward, whatever happens: a failure is a notice, never a fallback to typing,
    /// because the focused window is the game you are playing.
    /// </summary>
    private async Task SendToOrcaAsync(string text)
    {
        if (DeliverToOrca is not { } deliver)
        {
            ReportNotice("Orca is not set up — message not sent");
            return;
        }

        (OrcaDelivery Outcome, string? Error) result;
#pragma warning disable CA1031 // any failure of the CLI must stay inside Vox-Scribe
        try
        {
            result = await deliver(text, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            result = (OrcaDelivery.Failed, e.Message);
        }
#pragma warning restore CA1031

        // Never journalled: undo backspaces into the focused window, and this text is not there.
        switch (result.Outcome)
        {
            case OrcaDelivery.NoTarget:
                ReportNotice("No Orca chat yet — write in one first; message not sent");
                break;
            case OrcaDelivery.Failed:
                ReportNotice($"Orca did not take the message — {result.Error ?? "unknown error"}");
                break;
        }
    }

    /// <summary>Adds a closed segment to the ordered transcription chain.</summary>
    /// <remarks>Callers must hold <see cref="_segments"/>.</remarks>
    private void Queue(ReadOnlyMemory<float> piece)
    {
        // Silence is never sent: a recogniser given nothing invents something, and that is
        // where the stray "thank you" at the end of an utterance comes from.
        if (!StreamingSegmenter.HasSpeech(piece.Span)) return;

        var task = TranscribeSegmentAsync(_chain, piece);
        _chain = task;
        _queued.Add(task);
        _pieces.Add(piece);
    }

    private async Task<Segment> TranscribeSegmentAsync(Task previous, ReadOnlyMemory<float> piece)
    {
        var saidAt = Stopwatch.GetTimestamp();

        // Strictly one at a time and strictly in order: the segments have to be joined in the
        // order they were spoken, and the local engine already uses every core it wants — two
        // inferences at once make both of them slower.
        // This never faults — see the catch below — so awaiting it cannot cascade a failure
        // down the chain.
        await previous.ConfigureAwait(false);

        try
        {
            // Never faults: the load task reports its own failure through the notice.
            await _loading.ConfigureAwait(false);

            string? raw;
            try
            {
                raw = await _transcriber
                    .TranscribeAsync(piece, _bias, CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                return Segment.Empty with { Lost = true };
            }

            var trimmed = raw?.Trim() ?? string.Empty;
            if (trimmed.Length == 0 || _cancelled) return Segment.Empty;

            // The dictionary runs on every segment and unconditionally. Biasing only raises
            // the odds of the right word; this is the pass that guarantees it.
            // ponytail: a correction phrase straddling a segment boundary is missed —
            // boundaries sit in pauses, so that is a phrase said with a pause through it.
            var (corrected, applied) = PhraseText.Correct(_corrector!, trimmed, SpokenPunctuation);

            var separator = PhraseText.Separator(_heard);
            var before = _heard;
            var asHeard = corrected;
            _heard += separator + corrected;
            CleanPhrase(corrected);
            Changed?.Invoke(this, EventArgs.Empty);

            if (InjectIncrementally)
            {
                corrected = await CleanBeforeTypingAsync(corrected, saidAt).ConfigureAwait(false);
                if (_cancelled) return Segment.Empty;
                _heard = before + separator + corrected;

                // Only the first phrase meets text that was already there.
                if (separator.Length == 0 && Journal.InjectedText.Length == 0)
                    await TypeFirstAsync(corrected).ConfigureAwait(false);
                else
                    await TypeAsync(separator + corrected).ConfigureAwait(false);
            }

            return new Segment(corrected, applied) { AsHeard = asHeard };
        }
        catch (Exception)
        {
            // ponytail: one bad segment loses one segment, not the sentence around it — and
            // the chain stays intact for the ones behind it. There is no logger down here in
            // Core; if this needs diagnosing, add one to the transcriber, which knows why.
            return Segment.Empty;
        }
    }

    /// <summary>Exact-zero samples seen in a row this utterance; -1 once the notice went out.</summary>
    private int _zeroSamples;

    /// <summary>How much digital silence means the OS, not the room, is the source.</summary>
    private const double BlockedMicrophoneSeconds = 1.5;

    /// <summary>
    /// When Windows' microphone privacy switch is off, WASAPI does not fail — it delivers
    /// exact zeros. A live microphone always has a noise floor, so a run of precisely zero
    /// is the only tell there is, and this is the one place every chunk passes through.
    /// </summary>
    private void DetectBlockedMicrophone(AudioChunk chunk)
    {
        if (_zeroSamples < 0) return;

        _zeroSamples = chunk.Samples.Span.IndexOfAnyExcept(0f) < 0
            ? _zeroSamples + chunk.Samples.Length
            : 0;

        if (_zeroSamples < BlockedMicrophoneSeconds * AudioChunk.SampleRate) return;

        _zeroSamples = -1;
        ReportNotice($"{_capture.DeviceName ?? "Microphone"} delivers silence — check Windows microphone privacy settings");
    }

    private void SetState(DictationState state)
    {
        // Every stop leaves Recording here, under the gate, so a next press cannot slip between.
        if (State == DictationState.Recording && state != DictationState.Recording)
        {
            _ = _voiceChat?.Unmute();
            _cues?.Stop();
        }

        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        _hotkey.Pressed -= OnPlainPressed;
        _hotkey.Released -= OnReleased;
        _hotkey.Dispose();

        foreach (var (key, pressed, holds) in _optional)
        {
            key.Pressed -= pressed;
            if (holds) key.Released -= OnReleased;
            key.Dispose();
        }

        if (_recording is not null)
        {
            await _recording.CancelAsync().ConfigureAwait(false);
            _recording.Dispose();
        }

        // Awaited: the process exits right after this, and the key-up must leave first.
        if (_voiceChat is not null) await _voiceChat.Unmute().ConfigureAwait(false);

        await _capture.DisposeAsync().ConfigureAwait(false);
        await _transcriber.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }

    private enum UtteranceMode
    {
        /// <summary>Typed where the caret is.</summary>
        Dictation,

        /// <summary>Sent to Claude, with Return.</summary>
        Command,

        /// <summary>An instruction that rewrites the selection.</summary>
        Edit,

        /// <summary>Handed to an Orca chat.</summary>
        Orca,
    }

    /// <summary>The finished text, and what its cleanup did; the last two are null when none ran.</summary>
    private readonly record struct Cleaned(string Text, string? RawText = null, TimeSpan? Time = null, bool? Failed = null);

    /// <summary>One transcribed segment, the corrections it took, and whether it never got its text.</summary>
    private readonly record struct Segment(string Text, IReadOnlyList<AppliedCorrection> Corrections, bool Lost = false)
    {
        public static Segment Empty { get; } = new(string.Empty, []);

        /// <summary>The words before <see cref="CleanBeforeTypingAsync"/>.</summary>
        public string AsHeard { get; init; } = Text;
    }
}
