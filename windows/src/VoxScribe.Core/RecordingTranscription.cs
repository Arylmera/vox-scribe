using System.Diagnostics;
using VoxScribe.Abstractions;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>Transcribes a finished recording: split, transcribe, correct, join.</summary>
/// <remarks>Shared by a retried dictation and an imported file. Nothing is cleaned or typed.</remarks>
/// <param name="transcriber">The recogniser.</param>
/// <param name="dictionary">Its corrections and terms.</param>
/// <param name="spokenPunctuation">Whether "virgule" is written as a comma.</param>
/// <param name="loading">The model load under way, waited for as a dictation does; null waits for nothing.</param>
public sealed class RecordingTranscription(
    ITranscriber transcriber, Func<IReadOnlyList<DictionaryEntry>> dictionary, Func<bool> spokenPunctuation, Func<Task>? loading = null)
{
    /// <summary>The record for the history, or null when nothing was said.</summary>
    /// <exception cref="TranscriptionFailedException">The recogniser could not be asked.</exception>
    public async Task<TranscriptRecord?> TranscribeAsync(DateTimeOffset at, float[] samples, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (loading is not null) await loading().WaitAsync(cancellationToken).ConfigureAwait(false);
        var watch = Stopwatch.StartNew();
        var entries = dictionary();
        var corrector = new DictionaryCorrector(entries);
        var bias = DictionaryCorrector.BiasPhrases(entries);
        var phrases = new List<string>();
        var corrections = new List<AppliedCorrection>();
        foreach (var piece in AudioSegmenter.Split(samples))
        {
            // As while dictating: a recogniser given silence invents something.
            if (!StreamingSegmenter.HasSpeech(piece.Span)) continue;
            var raw = (await transcriber.TranscribeAsync(piece, bias, cancellationToken).ConfigureAwait(false)).Trim();
            if (raw.Length == 0) continue;
            var (corrected, applied) = PhraseText.Correct(corrector, raw, spokenPunctuation());
            phrases.Add(corrected);
            corrections.AddRange(applied);
        }

        var text = PhraseText.Join(phrases);
        return text.Length == 0
            ? null
            : new TranscriptRecord
            {
                At = at,
                AudioSeconds = (double)samples.Length / AudioChunk.SampleRate,
                ProcessingSeconds = watch.Elapsed.TotalSeconds,
                Text = text,
                Corrections = corrections.Count > 0 ? corrections : null,
            };
    }
}
