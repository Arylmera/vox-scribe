namespace VoxScribe.Abstractions;

/// <summary>
/// The engine could not be asked, as opposed to answering that nothing was said. The caller
/// still holds the audio and can keep it.
/// </summary>
public sealed class TranscriptionFailedException : Exception
{
    /// <summary>A failure with no detail.</summary>
    public TranscriptionFailedException() { }

    /// <summary>A failure described by <paramref name="message"/>.</summary>
    public TranscriptionFailedException(string message) : base(message) { }

    /// <summary>A failure caused by <paramref name="innerException"/>.</summary>
    public TranscriptionFailedException(string message, Exception innerException) : base(message, innerException) { }
}
