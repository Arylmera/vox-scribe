namespace VoxScribe.Abstractions;

/// <summary>
/// A block of captured audio: mono, 32-bit float, 16 kHz, samples in [-1, 1].
/// </summary>
/// <remarks>
/// The format is fixed at this boundary on purpose. Every speech model this app will use
/// wants 16 kHz mono float, and resampling is a device concern — so the platform layer deals
/// with whatever the hardware offers and nothing above it ever has to ask.
/// </remarks>
/// <param name="Samples">Owned by the receiver. The producer must not reuse the buffer.</param>
public readonly record struct AudioChunk(ReadOnlyMemory<float> Samples)
{
    /// <summary>The sample rate every implementation must deliver.</summary>
    public const int SampleRate = 16000;

    /// <summary>Duration of this chunk.</summary>
    public TimeSpan Duration => TimeSpan.FromSeconds((double)Samples.Length / SampleRate);

    /// <summary>
    /// Root-mean-square amplitude, 0…1. Drives the level meter.
    /// </summary>
    public float Rms()
    {
        var span = Samples.Span;
        if (span.Length == 0) return 0;

        double sum = 0;
        foreach (var sample in span) sum += (double)sample * sample;
        return (float)Math.Sqrt(sum / span.Length);
    }
}

/// <summary>Captures microphone audio.</summary>
/// <remarks>
/// Implementations must deliver <see cref="AudioChunk"/>s already converted to 16 kHz mono
/// float, and must hand over buffers they will not touch again — the single most common
/// audio bug on every platform is a capture callback reusing one array.
/// </remarks>
public interface IAudioCapture : IAsyncDisposable
{
    /// <summary>Whether capture is currently running.</summary>
    bool IsCapturing { get; }

    /// <summary>The microphone last opened, by its Windows name; null when unknown.</summary>
    string? DeviceName => null;

    /// <summary>Starts capture and yields chunks until cancelled.</summary>
    IAsyncEnumerable<AudioChunk> CaptureAsync(CancellationToken cancellationToken);
}

/// <summary>Raised when the push-to-talk key goes down or comes up.</summary>
public interface IHotkeySource : IDisposable
{
    /// <summary>The key is held.</summary>
    event EventHandler? Pressed;

    /// <summary>The key was released.</summary>
    event EventHandler? Released;

    /// <summary>Begins listening.</summary>
    /// <returns>False if the hook could not be installed.</returns>
    bool Start();

    /// <summary>Stops listening.</summary>
    /// <remarks>Not named <c>Stop</c>: that is a reserved word in VB, which CA1716 flags
    /// on any interface member.</remarks>
    void StopListening();
}

/// <summary>Types text into whatever application currently has focus.</summary>
public interface ITextInjector
{
    /// <summary>Inserts <paramref name="text"/> at the caret of the focused control.</summary>
    /// <returns>False if the text could not be delivered.</returns>
    ValueTask<bool> InjectAsync(string text, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a single backspace keystroke to the focused control (deletes one
    /// character/newline backward from the caret). Callers loop for counts —
    /// keeping the platform layer a single logic-free keystroke.
    /// </summary>
    ValueTask<bool> BackspaceAsync(CancellationToken cancellationToken);

    /// <summary>Sends a single Return keystroke — submits in a terminal or chat box.</summary>
    ValueTask<bool> EnterAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Copies the focused control's selection as text, leaving the user's clipboard as it was.
    /// </summary>
    /// <returns>The selected text, or null when nothing was copied (no selection, or no text in it).</returns>
    ValueTask<string?> CopySelectionAsync(CancellationToken cancellationToken);
}

/// <summary>Where the next injected text will land.</summary>
/// <param name="Window">Identity of the focused window; only ever compared.</param>
/// <param name="TextBefore">The last few characters before the caret, or null when the app does not expose them.</param>
/// <param name="Elevated">Whether Windows will refuse our keystrokes: the window has more rights than we do.</param>
public sealed record InsertionTarget(long Window, string? TextBefore, bool Elevated);

/// <summary>Looks at the focused control just before text is typed into it.</summary>
public interface IInsertionPoint
{
    /// <summary>Describes the focused control, or null when nothing has focus.</summary>
    /// <param name="readText">Whether to read the text before the caret; false leaves it alone.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    ValueTask<InsertionTarget?> InspectAsync(bool readText, CancellationToken cancellationToken);
}

/// <summary>Presses or releases one key system-wide.</summary>
/// <remarks>Logic-free: pairing and ordering belong to the caller.</remarks>
public interface IKeySender
{
    /// <summary>Sends one key event, invisible to the app's own hook.</summary>
    /// <returns>False if the key could not be sent.</returns>
    bool SendKey(int virtualKey, bool down);
}

/// <summary>
/// Remembers where dictated text should land, so the user is free to look elsewhere while
/// speaking.
/// </summary>
/// <remarks>
/// Capture happens at shortcut press, restore just before the text is typed. Both are best
/// effort: a null capture or a false restore means "type wherever focus is now", which is
/// the behaviour the app had before anchoring existed.
/// </remarks>
public interface IFocusAnchor
{
    /// <summary>Captures the current target, or null if there is none or it took too long.</summary>
    ValueTask<IFocusTarget?> CaptureAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Finds a visible top-level window whose title contains <paramref name="titleContains"/>
    /// (case-insensitive), or null. Command mode uses it to reach a Claude Code session the
    /// user is not looking at.
    /// </summary>
    ValueTask<IFocusTarget?> FindAsync(string titleContains, CancellationToken cancellationToken);
}

/// <summary>A captured focus target that can bring itself back.</summary>
public interface IFocusTarget
{
    /// <summary>Brings the window forward and re-focuses the control.</summary>
    /// <returns>False if the target could not be restored; the caller types anyway.</returns>
    ValueTask<bool> RestoreAsync(CancellationToken cancellationToken);
}

/// <summary>Turns audio into text.</summary>
public interface ITranscriber : IAsyncDisposable
{
    /// <summary>Whether the model is loaded and ready.</summary>
    bool IsReady { get; }

    /// <summary>Loads the model. Slow — call once, at startup or first use.</summary>
    ValueTask<bool> LoadAsync(CancellationToken cancellationToken);

    /// <summary>Transcribes one utterance.</summary>
    /// <param name="samples">16 kHz mono float, in [-1, 1].</param>
    /// <param name="biasPhrases">
    /// Dictionary terms to bias the recogniser toward. May be ignored by engines that don't
    /// support it — the correction pass is what actually guarantees spelling.
    /// </param>
    /// <param name="cancellationToken">Cancels a transcription in flight.</param>
    /// <returns>The text, or empty when nothing was said.</returns>
    /// <exception cref="TranscriptionFailedException">The engine could not be asked; the audio is worth keeping.</exception>
    ValueTask<string> TranscribeAsync(
        ReadOnlyMemory<float> samples,
        IReadOnlyList<string> biasPhrases,
        CancellationToken cancellationToken);
}

/// <summary>
/// Wall-clock time, behind an interface so timing logic is testable.
/// </summary>
/// <remarks>
/// Anything that measures a duration takes one of these. A test that depends on the real
/// clock is a test that fails on a slow CI runner.
/// </remarks>
public interface IClock
{
    /// <summary>The current instant.</summary>
    DateTimeOffset Now { get; }
}

/// <inheritdoc cref="IClock"/>
public sealed class SystemClock : IClock
{
    /// <summary>The shared instance.</summary>
    public static SystemClock Instance { get; } = new();

    /// <inheritdoc />
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Plays synthesised speech.</summary>
/// <remarks>Logic-free: one clip at a time, stopped at once by the token.</remarks>
public interface IAudioPlayer
{
    /// <summary>Plays a WAV clip to the default output device and completes when it ends.</summary>
    /// <param name="wav">A complete RIFF/WAVE file.</param>
    /// <param name="cancellationToken">Stops playback immediately; the task then completes.</param>
    Task PlayAsync(byte[] wav, CancellationToken cancellationToken);
}

/// <summary>A hook that can also tell when a key outside its own shortcut goes down.</summary>
public interface IKeyActivity
{
    /// <summary>Raised with the virtual-key code of every key that is not part of the shortcut.</summary>
    event EventHandler<int>? OtherKeyDown;
}

/// <summary>Decodes an audio file from disk.</summary>
public interface IAudioFileReader
{
    /// <summary>The file as 16 kHz mono, or null when it cannot be decoded or is longer than the limit.</summary>
    float[]? Read(string path, TimeSpan limit);
}
