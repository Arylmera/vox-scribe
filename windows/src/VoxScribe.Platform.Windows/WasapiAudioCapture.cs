using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using VoxScribe.Abstractions;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace VoxScribe.Platform.Windows;

/// <summary>
/// Microphone capture through WASAPI, delivering 16 kHz mono float.
/// </summary>
/// <remarks>
/// <para>
/// WASAPI shared mode normally pins you to the engine mix format (typically 48 kHz stereo),
/// but <c>AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM</c> inserts a channel matrixer and a sample-rate
/// converter, and NAudio's <see cref="WasapiCapture"/> sets that flag unconditionally. So the
/// first attempt simply asks the OS for the format the model wants.
/// </para>
/// <para>
/// The flag is named AUTOCONVERT<b>PCM</b> and the docs do not say whether IEEE float is
/// accepted as a client format. Since this cannot be tested here, the code tries three
/// formats in order and falls back to converting in managed code. All three paths produce the
/// same thing, so callers never see the difference.
/// </para>
/// </remarks>
public sealed class WasapiAudioCapture : IAudioCapture
{
    private const int BufferMilliseconds = 50;

    private readonly Func<string?> _deviceId;
    private WasapiCapture? _capture;

    private Channel<float[]>? _channel;
    private BufferedWaveProvider? _rawSink;
    private WdlResamplingSampleProvider? _pipeline;
    private bool _nativeTargetFormat;
    private float[] _pullBuffer = [];

    /// <summary>Captures from the device the settings name, or the default when they name none.</summary>
    /// <param name="deviceId">
    /// Asked at the start of every recording, so a new choice needs no restart. Returns an
    /// <c>MMDevice.ID</c>, or null for the system default.
    /// </param>
    public WasapiAudioCapture(Func<string?> deviceId) => _deviceId = deviceId;

    /// <inheritdoc />
    public string? DeviceName { get; private set; }

    /// <inheritdoc />
    public bool IsCapturing { get; private set; }

    /// <inheritdoc />
    public async IAsyncEnumerable<AudioChunk> CaptureAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        StartCapture();

        try
        {
            await foreach (var buffer in _channel!.Reader
                .ReadAllAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return new AudioChunk(buffer);
            }
        }
        finally
        {
            StopCapture();
        }
    }

    private void StartCapture()
    {
        using var enumerator = new MMDeviceEnumerator();
        // Console, not Communications: it is the one Windows Settings shows as selected. The
        // communications default is a second, near-hidden choice that can stay on a headset
        // nobody is wearing.
        var device = _deviceId() is { } id
            ? enumerator.GetDevice(id)
            : enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        DeviceName = device.FriendlyName;

        // Bounded and drop-oldest so a slow consumer can never block the capture thread.
        // Losing the oldest audio is bad; stalling the audio engine is worse.
        _channel = Channel.CreateBounded<float[]>(new BoundedChannelOptions(512)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleWriter = true,
            SingleReader = true,
        });

        foreach (var attempt in Formats(device))
        {
            var capture = new WasapiCapture(device, useEventSync: true, BufferMilliseconds)
            {
                ShareMode = AudioClientShareMode.Shared,
            };

            try
            {
                capture.WaveFormat = attempt;

                // Before StartRecording: it starts the capture thread, whose first buffer can
                // arrive at once and needs the converter.
                _nativeTargetFormat =
                    capture.WaveFormat.SampleRate == AudioChunk.SampleRate &&
                    capture.WaveFormat.Channels == 1 &&
                    capture.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;

                if (!_nativeTargetFormat) BuildManagedConverter(capture.WaveFormat);

                capture.DataAvailable += OnDataAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                capture.StartRecording();

                _capture = capture;
                IsCapturing = true;
                return;
            }
            catch (Exception ex) when (ex is COMException or ArgumentException or NotSupportedException)
            {
                capture.DataAvailable -= OnDataAvailable;
                capture.RecordingStopped -= OnRecordingStopped;
                capture.Dispose();
            }
        }

        throw new InvalidOperationException("Could not open the microphone in any supported format.");
    }

    /// <summary>Formats to try, best first.</summary>
    private static IEnumerable<WaveFormat> Formats(MMDevice device)
    {
        // Exactly what the model wants — the OS resamples for us if it accepts this.
        yield return WaveFormat.CreateIeeeFloatWaveFormat(AudioChunk.SampleRate, 1);

        // Right rate and channel count, integer samples. Cheap to convert.
        yield return new WaveFormat(AudioChunk.SampleRate, 16, 1);

        // Whatever the engine is already running at; we convert in managed code.
        yield return device.AudioClient.MixFormat;
    }

    private void BuildManagedConverter(WaveFormat source)
    {
        _rawSink = new BufferedWaveProvider(source)
        {
            BufferDuration = TimeSpan.FromSeconds(3),
            DiscardOnBufferOverflow = true,
        };

        ISampleProvider provider = _rawSink.ToSampleProvider();
        if (source.Channels == 2)
        {
            provider = new StereoToMonoSampleProvider(provider) { LeftVolume = 0.5f, RightVolume = 0.5f };
        }
        else if (source.Channels > 2)
        {
            provider = new DownmixSampleProvider(provider);
        }

        // WDL, not MediaFoundationResampler: pure managed, so no COM apartment concerns and
        // nothing extra to extract from a single-file bundle.
        _pipeline = new WdlResamplingSampleProvider(provider, AudioChunk.SampleRate);
        _pullBuffer = new float[AudioChunk.SampleRate / 10];
    }

    /// <summary>
    /// Runs on NAudio's dedicated capture thread — never the UI thread.
    /// </summary>
    /// <remarks>
    /// <b>The buffer is reused on every callback.</b> <c>WasapiCapture</c> allocates one array
    /// in <c>InitializeCaptureDevice</c> and hands out the same reference every time, and
    /// <c>WaveInEventArgs</c> stores it without cloning. Anything retained past the end of
    /// this method is overwritten in place by the next callback. Copy, always.
    /// </remarks>
    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (e.BytesRecorded == 0) return;

        if (_nativeTargetFormat)
        {
            var count = e.BytesRecorded / sizeof(float);
            var owned = new float[count];
            MemoryMarshal.Cast<byte, float>(e.Buffer.AsSpan(0, e.BytesRecorded)).CopyTo(owned);
            Publish(owned);
            return;
        }

        _rawSink!.AddSamples(e.Buffer, 0, e.BytesRecorded);   // AddSamples copies internally

        // Drain until the resampler starves. A zero read means "no more buffered input right
        // now" — it is not end-of-stream and not an error.
        while (true)
        {
            var read = _pipeline!.Read(_pullBuffer, 0, _pullBuffer.Length);
            if (read == 0) return;

            var owned = new float[read];
            Array.Copy(_pullBuffer, owned, read);
            Publish(owned);
        }
    }

    // Blocked-microphone detection (a run of exact zeros) lives in DictationEngine, where it
    // is tested and where the notice reaches the pill; this layer stays logic-free.
    private void Publish(float[] samples) => _channel?.Writer.TryWrite(samples);   // TryWrite never blocks

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        // A non-null exception here is usually AUDCLNT_E_DEVICE_INVALIDATED — the device was
        // unplugged or reconfigured mid-capture.
        _channel?.Writer.TryComplete(e.Exception);
        IsCapturing = false;
    }

    private void StopCapture()
    {
        if (_capture is null) return;

        _capture.DataAvailable -= OnDataAvailable;
        _capture.RecordingStopped -= OnRecordingStopped;
        try { _capture.StopRecording(); } catch (COMException) { /* already gone */ }
        _capture.Dispose();
        _capture = null;

        _channel?.Writer.TryComplete();
        IsCapturing = false;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        StopCapture();
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// Averages an arbitrary number of channels down to one.
/// </summary>
/// <remarks>
/// NAudio's <see cref="StereoToMonoSampleProvider"/> handles exactly two channels. USB audio
/// interfaces routinely present four or eight.
/// </remarks>
internal sealed class DownmixSampleProvider : ISampleProvider
{
    private readonly ISampleProvider _source;
    private readonly int _channels;
    private float[] _buffer = [];

    public DownmixSampleProvider(ISampleProvider source)
    {
        _source = source;
        _channels = source.WaveFormat.Channels;
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
    }

    public WaveFormat WaveFormat { get; }

    public int Read(float[] buffer, int offset, int count)
    {
        var needed = count * _channels;
        if (_buffer.Length < needed) _buffer = new float[needed];

        var read = _source.Read(_buffer, 0, needed);
        var frames = read / _channels;

        for (var frame = 0; frame < frames; frame++)
        {
            float sum = 0;
            for (var channel = 0; channel < _channels; channel++)
            {
                sum += _buffer[(frame * _channels) + channel];
            }
            buffer[offset + frame] = sum / _channels;
        }

        return frames;
    }
}
