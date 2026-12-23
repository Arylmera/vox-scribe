using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using VoxScribe.Abstractions;

namespace VoxScribe.Speech;

/// <summary>
/// OpenAI-compatible remote transcription — POSTs a WAV to <c>/v1/audio/transcriptions</c>.
/// </summary>
/// <remarks>
/// <para>
/// Built for a LiteLLM gateway fronting a Mac MLX Parakeet server (~250 ms warm over LAN),
/// but speaks the plain OpenAI audio API so any compatible backend works. Model-name routing
/// and Mac→NAS fallback are the gateway's job, not this class's.
/// </para>
/// <para>
/// A failure that may pass (no connection, 408, 429, 5xx) is retried once. A lasting one throws
/// <see cref="TranscriptionFailedException"/>, so the engine keeps the audio. The bias phrases are
/// accepted and ignored — the dictionary correction pass is the guarantee, as with the local
/// engine.
/// </para>
/// </remarks>
public sealed class RemoteTranscriber : ITranscriber
{
    /// <summary>
    /// Shared across instances, with the bearer sent per request. The transcriber is
    /// rebuilt on every settings change, and a client per instance leaks its sockets each
    /// time — same pattern as <c>TextCleaner</c>.
    /// </summary>
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly Uri _endpoint;
    private readonly string _model;
    private readonly string? _apiKey;
    private readonly Action<string>? _onFailure;
    private readonly HttpClient _http;
    private readonly TimeSpan _retryDelay;

    private const int Attempts = 2;
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromMilliseconds(400);

    /// <param name="baseUrl">API base, e.g. <c>http://192.168.1.100:4000/v1</c>.</param>
    /// <param name="model">Model name the gateway routes on, e.g. <c>stt-mac</c>.</param>
    /// <param name="apiKey">Bearer key, or null for unauthenticated endpoints.</param>
    /// <param name="onFailure">
    /// Told, in one short sentence, why a transcription failed for good, for the pill and the log.
    /// </param>
    /// <param name="handler">Replaces the network in tests.</param>
    /// <param name="retryDelay">The wait before the retry; 400 ms by default.</param>
    public RemoteTranscriber(string baseUrl, string model, string? apiKey, Action<string>? onFailure = null,
        HttpMessageHandler? handler = null, TimeSpan? retryDelay = null)
    {
        _endpoint = new Uri(baseUrl.TrimEnd('/') + "/audio/transcriptions");
        _model = model;
        _apiKey = apiKey;
        _onFailure = onFailure;
        _http = handler is null ? Http : new HttpClient(handler, disposeHandler: false);
        _retryDelay = retryDelay ?? DefaultRetryDelay;
    }

    /// <inheritdoc />
    /// <remarks>Always ready: there is no model to load, and the network is probed per
    /// utterance — a dead link at startup says nothing about the link at dictation time.</remarks>
    public bool IsReady => true;

    /// <inheritdoc />
    public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

    /// <inheritdoc />
    public async ValueTask<string> TranscribeAsync(
        ReadOnlyMemory<float> samples,
        IReadOnlyList<string> biasPhrases,
        CancellationToken cancellationToken)
    {
        if (samples.Length == 0) return string.Empty;

        var wav = WavFile.Encode(samples.Span);
        for (var attempt = 1; ; attempt++)
        {
            var (text, failure, passing) = await PostAsync(wav, cancellationToken).ConfigureAwait(false);
            if (failure is null) return text;

            if (!passing || attempt == Attempts)
            {
                _onFailure?.Invoke($"Transcription failed — {failure}");
                throw new TranscriptionFailedException(failure);
            }

            await Task.Delay(_retryDelay, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>One request: the text, or why there is none and whether asking again may help.</summary>
    private async Task<(string Text, string? Failure, bool Passing)> PostAsync(byte[] audio, CancellationToken cancellationToken)
    {
        using var content = new MultipartFormDataContent();
        var wav = new ByteArrayContent(audio);
        wav.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        content.Add(wav, "file", "utterance.wav");
        content.Add(new StringContent(_model), "model");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _endpoint) { Content = content };
            if (!string.IsNullOrEmpty(_apiKey))
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

            using var response = await _http.SendAsync(request, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var status = response.StatusCode;
                var passing = (int)status >= 500 || status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests;
                return (string.Empty, $"gateway answered {(int)status}", passing);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            // Silence is an empty text. No text at all is an error sent with a 200.
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                ? (text.GetString()!.Trim(), null, false)
                : (string.Empty, "answer without a text", false);
        }
        catch (HttpRequestException e)
        {
            return (string.Empty, $"gateway unreachable ({e.Message})", true);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // HttpClient timeout, not a user cancel. Not retried: 30 s have already passed.
            return (string.Empty, "gateway did not answer in time", false);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // A 200 with a body that is not JSON — a proxy error page, a truncated stream.
            return (string.Empty, $"unreadable answer ({e.Message})", false);
        }
    }

    /// <inheritdoc />
    /// <remarks>The client is shared and outlives any one instance; nothing to release.</remarks>
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
