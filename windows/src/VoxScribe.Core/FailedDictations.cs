using System.Diagnostics;
using System.Globalization;
using System.Text;
using VoxScribe.Abstractions;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>An utterance at least one phrase of which could not be transcribed.</summary>
/// <param name="At">When the key was released.</param>
/// <param name="Samples">The whole utterance, 16 kHz mono, so a retry gives the full text.</param>
public sealed record FailedDictation(DateTimeOffset At, ReadOnlyMemory<float> Samples);

/// <summary>
/// Audio the gateway never turned into text, one WAV per dictation named after its time, kept
/// until a retry succeeds or the user discards it.
/// </summary>
public sealed class FailedDictations
{
    /// <summary>How many are kept; the oldest go first.</summary>
    public const int Limit = 20;

    /// <summary>Failures in a row that mean the engine is down, and not one recording refused.</summary>
    private const int GiveUpAfter = 2;

    private readonly string _directory;
    private readonly ITranscriber _transcriber;
    private readonly Func<IReadOnlyList<DictionaryEntry>> _dictionary;
    private readonly Func<bool> _spokenPunctuation;
    private int _retrying;

    /// <summary>Keeps audio in <paramref name="directory"/>, created on the first failure.</summary>
    public FailedDictations(
        string directory, ITranscriber transcriber,
        Func<IReadOnlyList<DictionaryEntry>> dictionary, Func<bool> spokenPunctuation)
    {
        _directory = directory;
        _transcriber = transcriber;
        _dictionary = dictionary;
        _spokenPunctuation = spokenPunctuation;
    }

    /// <summary>The default location.</summary>
    public static string DefaultDirectory => DataDirectory.File("failed");

    /// <summary>How many dictations are waiting.</summary>
    public int Count => Files().Count;

    /// <summary>Raised when <see cref="Count"/> may have changed. Any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Saves <paramref name="failed"/>. False if the disk refused it.</summary>
    public bool Add(FailedDictation failed)
    {
        ArgumentNullException.ThrowIfNull(failed);
        try
        {
            Directory.CreateDirectory(_directory);
            var name = failed.At.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            File.WriteAllBytes(Path.Combine(_directory, name + ".wav"), WavFile.Encode(failed.Samples.Span));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        foreach (var old in Files().SkipLast(Limit)) TryDelete(old.Path);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Transcribes everything waiting, oldest first. Each text goes to <paramref name="save"/>
    /// before its audio is deleted; whatever fails again stays. Two failures in a row end the retry.
    /// </summary>
    /// <returns>How many were recovered; 0 when a retry is already running.</returns>
    public async Task<int> RetryAsync(Action<TranscriptRecord> save, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);
        if (Interlocked.Exchange(ref _retrying, 1) == 1) return 0;
        var recovered = 0;
        var failures = 0;
        try
        {
            foreach (var (path, at) in Files())
            {
                try
                {
                    if (WavFile.Decode(await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false)) is not { } samples)
                        continue;
                    if (await TranscribeAsync(at, samples, cancellationToken).ConfigureAwait(false) is not { } record) continue;
                    failures = 0;

                    // Discarded while it was being transcribed: it stays gone.
                    if (!File.Exists(path)) continue;
                    save(record);
                    File.Delete(path);
                    recovered++;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // Still on disk: the next retry gets it.
                    if (e is TranscriptionFailedException && ++failures == GiveUpAfter) break;
                }
            }
        }
        finally
        {
            Volatile.Write(ref _retrying, 0);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return recovered;
    }

    /// <summary>Deletes all the audio.</summary>
    public void Clear()
    {
        foreach (var (path, _) in Files()) TryDelete(path);

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* still counted, so still shown */ }
    }

    private async Task<TranscriptRecord?> TranscribeAsync(DateTimeOffset at, float[] samples, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var entries = _dictionary();
        var corrector = new DictionaryCorrector(entries);
        var bias = DictionaryCorrector.BiasPhrases(entries);
        var text = new StringBuilder();
        var corrections = new List<AppliedCorrection>();
        foreach (var piece in AudioSegmenter.Split(samples))
        {
            var raw = (await _transcriber.TranscribeAsync(piece, bias, cancellationToken).ConfigureAwait(false)).Trim();
            if (raw.Length == 0) continue;
            var (corrected, applied) = corrector.Apply(raw);
            if (_spokenPunctuation()) corrected = VoiceCommandProcessor.Apply(corrected);
            if (text.Length > 0 && text[^1] != '\n') text.Append(' ');
            text.Append(corrected);
            corrections.AddRange(applied);
        }

        return text.Length == 0
            ? null
            : new TranscriptRecord
            {
                At = at,
                AudioSeconds = (double)samples.Length / AudioChunk.SampleRate,
                ProcessingSeconds = watch.Elapsed.TotalSeconds,
                Text = text.ToString(),
                Corrections = corrections.Count > 0 ? corrections : null,
            };
    }

    /// <summary>The files whose name is a time, oldest first. Anything else is not ours.</summary>
    private List<(string Path, DateTimeOffset At)> Files()
    {
        if (!Directory.Exists(_directory)) return [];
        return [.. Directory.EnumerateFiles(_directory, "*.wav")
            .Select(path => (Path: path, Ok: long.TryParse(
                Path.GetFileNameWithoutExtension(path), NumberStyles.None, CultureInfo.InvariantCulture, out var ms)
                && ms <= DateTimeOffset.MaxValue.ToUnixTimeMilliseconds(), Ms: ms))
            .Where(f => f.Ok)
            .OrderBy(f => f.Ms)
            .Select(f => (f.Path, DateTimeOffset.FromUnixTimeMilliseconds(f.Ms)))];
    }
}
