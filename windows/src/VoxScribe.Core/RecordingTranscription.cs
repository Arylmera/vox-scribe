using System.Diagnostics;
using System.Text;
using VoxScribe.Abstractions;
using VoxScribe.Dictionary;

namespace VoxScribe.Core;

/// <summary>Transcribes a finished recording: split, transcribe, correct, join.</summary>
/// <remarks>Shared by a retried dictation and an imported file. Nothing is cleaned or typed.</remarks>
public sealed class RecordingTranscription(
    ITranscriber transcriber, Func<IReadOnlyList<DictionaryEntry>> dictionary, Func<bool> spokenPunctuation)
{
    /// <summary>The record for the history, or null when nothing was said.</summary>
    /// <exception cref="TranscriptionFailedException">The recogniser could not be asked.</exception>
    public async Task<TranscriptRecord?> TranscribeAsync(DateTimeOffset at, float[] samples, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var watch = Stopwatch.StartNew();
        var entries = dictionary();
        var corrector = new DictionaryCorrector(entries);
        var bias = DictionaryCorrector.BiasPhrases(entries);
        var text = new StringBuilder();
        var corrections = new List<AppliedCorrection>();
        foreach (var piece in AudioSegmenter.Split(samples))
        {
            // As while dictating: a recogniser given silence invents something.
            if (!StreamingSegmenter.HasSpeech(piece.Span)) continue;
            var raw = (await transcriber.TranscribeAsync(piece, bias, cancellationToken).ConfigureAwait(false)).Trim();
            if (raw.Length == 0) continue;
            var (corrected, applied) = corrector.Apply(raw);
            if (spokenPunctuation()) corrected = VoiceCommandProcessor.Apply(corrected);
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
}
