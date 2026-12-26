using VoxScribe.Abstractions;
using SherpaOnnx;

namespace VoxScribe.Speech;

/// <summary>
/// NVIDIA Parakeet TDT, running locally through sherpa-onnx.
/// </summary>
/// <remarks>
/// <para>
/// Windows has no counterpart to Apple's <c>SpeechAnalyzer</c>, so unlike the macOS build —
/// where Parakeet is an optional upgrade — this is the only engine, and the app cannot
/// transcribe until the model files are downloaded. See <c>docs/PARAKEET-WINDOWS.md</c>.
/// </para>
/// <para>
/// <b>CPU only, deliberately.</b> sherpa-onnx ships no GPU package at all — setting a CUDA
/// provider silently falls back to CPU. DirectML is several releases behind, forbids parallel
/// inference, and wants fixed tensor shapes, which a variable-length audio model cannot
/// provide. With int8 weights on four threads this runs roughly 40× faster than real time,
/// so none of that is worth the dependency.
/// </para>
/// <para>
/// <b>Biasing is not supported by this engine.</b> sherpa-onnx's offline recogniser has no
/// contextual-strings equivalent to Apple's <c>AnalysisContext</c>, so the dictionary's
/// correction pass carries the whole job on Windows. That pass was always the guarantee and
/// biasing only ever the nudge, so behaviour matches — the Windows build simply has one fewer
/// chance to get a name right before correction.
/// </para>
/// </remarks>
public sealed class ParakeetTranscriber : ITranscriber
{
    /// <summary>Threads for inference. Four measured fastest; eight measured slower.</summary>
    private const int Threads = 4;

    /// <summary>
    /// Feature dimension. <b>Must be 128</b> — the library defaults to 80, which is wrong for
    /// this model.
    /// </summary>
    private const int FeatureDim = 128;

    /// <summary>
    /// Model family. <b>Required.</b> Without it the model fails to load.
    /// </summary>
    private const string ModelType = "nemo_transducer";

    private readonly string _modelDirectory;
    private OfflineRecognizer? _recognizer;

    /// <summary>Quitting during an import must not free the native model under a decode.</summary>
    private readonly Lock _decoding = new();

    /// <summary>Points the engine at a folder of model files.</summary>
    /// <param name="modelDirectory">
    /// Must contain <c>encoder.int8.onnx</c>, <c>decoder.int8.onnx</c>,
    /// <c>joiner.int8.onnx</c> and <c>tokens.txt</c>.
    /// </param>
    public ParakeetTranscriber(string modelDirectory) => _modelDirectory = modelDirectory;

    /// <summary>Where the model is looked for, in order.</summary>
    /// <remarks>
    /// <para>
    /// <c>%LOCALAPPDATA%</c> first: it needs no administrator rights, so the app can download
    /// and update the model itself even when installed under Program Files.
    /// </para>
    /// <para>
    /// v3 (25 languages) before v2 (English only): both have the same file names and
    /// speed, and someone who downloaded v3 next to v2 did so to dictate in another
    /// language. <c>ModelDirectory</c> in settings overrides the search altogether.
    /// </para>
    /// </remarks>
    public static IEnumerable<string> DefaultSearchPaths()
    {
        foreach (var version in Versions) yield return DataDirectory.File("models", version);

        // AppContext.BaseDirectory, not Assembly.Location — the latter returns an empty
        // string in a single-file app, which silently resolves paths against the current
        // directory instead.
        foreach (var version in Versions)
            yield return Path.Combine(AppContext.BaseDirectory, "models", version);
    }

    private static readonly string[] Versions = ["parakeet-v3", "parakeet-v2"];

    /// <summary>Finds a directory containing a complete model, or null.</summary>
    public static string? Locate() => DefaultSearchPaths().FirstOrDefault(IsComplete);

    /// <summary>
    /// The model the app uses: the folder named in the settings when there is one, even over a
    /// model found elsewhere, else <see cref="Locate()"/>. Null when that holds no complete model.
    /// </summary>
    public static string? Locate(string? chosen) =>
        chosen is null ? Locate() : IsComplete(chosen) ? chosen : null;

    /// <summary>Whether <paramref name="directory"/> holds every required file.</summary>
    /// <remarks>
    /// Worth checking before loading: a truncated download fails with an opaque protobuf
    /// parse error that reads like a corrupt build rather than a missing byte range.
    /// </remarks>
    public static bool IsComplete(string directory) =>
        RequiredFiles.All(f => File.Exists(Path.Combine(directory, f)));

    /// <summary>The files the engine needs.</summary>
    public static IReadOnlyList<string> RequiredFiles { get; } =
    [
        "encoder.int8.onnx",
        "decoder.int8.onnx",
        "joiner.int8.onnx",
        "tokens.txt",
    ];

    /// <inheritdoc />
    public bool IsReady => _recognizer is not null;

    /// <inheritdoc />
    public ValueTask<bool> LoadAsync(CancellationToken cancellationToken)
    {
        if (_recognizer is not null) return ValueTask.FromResult(true);
        if (!IsComplete(_modelDirectory)) return ValueTask.FromResult(false);

        var config = new OfflineRecognizerConfig();
        config.FeatConfig.SampleRate = AudioChunk.SampleRate;
        config.FeatConfig.FeatureDim = FeatureDim;

        config.ModelConfig.Transducer.Encoder = Path.Combine(_modelDirectory, "encoder.int8.onnx");
        config.ModelConfig.Transducer.Decoder = Path.Combine(_modelDirectory, "decoder.int8.onnx");
        config.ModelConfig.Transducer.Joiner = Path.Combine(_modelDirectory, "joiner.int8.onnx");
        config.ModelConfig.Tokens = Path.Combine(_modelDirectory, "tokens.txt");
        config.ModelConfig.ModelType = ModelType;
        config.ModelConfig.NumThreads = Threads;
        config.ModelConfig.Provider = "cpu";
        config.DecodingMethod = "greedy_search";

        _recognizer = new OfflineRecognizer(config);
        return ValueTask.FromResult(true);
    }

    /// <inheritdoc />
    /// <remarks>
    /// <paramref name="biasPhrases"/> is accepted and ignored — see the class remarks. Audio
    /// longer than the encoder can handle is the caller's problem; <c>AudioSegmenter</c>
    /// splits it before this is reached.
    /// </remarks>
    public ValueTask<string> TranscribeAsync(
        ReadOnlyMemory<float> samples,
        IReadOnlyList<string> biasPhrases,
        CancellationToken cancellationToken)
    {
        if (samples.Length == 0) return ValueTask.FromResult(string.Empty);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_decoding)
        {
            if (_recognizer is null) throw new TranscriptionFailedException("speech model not loaded");

            using var stream = _recognizer.CreateStream();
            stream.AcceptWaveform(AudioChunk.SampleRate, samples.ToArray());
            _recognizer.Decode(stream);

            return ValueTask.FromResult(stream.Result.Text?.Trim() ?? string.Empty);
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_decoding)
        {
            _recognizer?.Dispose();
            _recognizer = null;
        }

        return ValueTask.CompletedTask;
    }
}
