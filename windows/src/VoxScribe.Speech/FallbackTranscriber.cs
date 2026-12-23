using VoxScribe.Abstractions;

namespace VoxScribe.Speech;

/// <summary>
/// Asks the gateway, and the local model only when the gateway fails.
/// </summary>
/// <remarks>
/// The local model costs hundreds of megabytes, so it is never held "just in case": it is
/// created on the first failure and disposed <see cref="KeepLoaded"/> after its last use.
/// </remarks>
public sealed class FallbackTranscriber : ITranscriber
{
    /// <summary>How long an unused local model stays in memory.</summary>
    public static readonly TimeSpan KeepLoaded = TimeSpan.FromSeconds(60);

    /// <summary>How long a failed gateway is left alone, so its timeout is paid once.</summary>
    public static readonly TimeSpan GatewayRest = TimeSpan.FromSeconds(60);

    private readonly ITranscriber _gateway;
    private readonly Func<ITranscriber?> _createLocal;
    private readonly Action<string>? _notice;
    private readonly TimeProvider _time;
    private readonly ITimer _unload;

    // The engine and a history RETRY can both be transcribing.
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly TimeSpan ShortestWait = TimeSpan.FromMilliseconds(100);

    private ITranscriber? _local;
    private long _lastUse;
    private long? _failedAt;
    private bool _disposed;

    /// <summary>Wraps a gateway.</summary>
    /// <param name="gateway">Asked first.</param>
    /// <param name="createLocal">Builds the local model, or returns null when none is installed.</param>
    /// <param name="notice">Told when the local model takes over, and when nothing could.</param>
    /// <param name="time">The clock, for tests.</param>
    public FallbackTranscriber(
        ITranscriber gateway, Func<ITranscriber?> createLocal, Action<string>? notice = null, TimeProvider? time = null)
    {
        _gateway = gateway;
        _createLocal = createLocal;
        _notice = notice;
        _time = time ?? TimeProvider.System;
        _unload = _time.CreateTimer(_ => _ = UnloadAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <inheritdoc />
    public bool IsReady => _gateway.IsReady;

    /// <summary>Loads the gateway side only; the local model waits for a failure.</summary>
    public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => _gateway.LoadAsync(cancellationToken);

    /// <inheritdoc />
    public async ValueTask<string> TranscribeAsync(
        ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken)
    {
        if (Resting && await TryLocalAsync(samples, biasPhrases, cancellationToken).ConfigureAwait(false) is { } rested)
            return rested;

        try
        {
            var text = await _gateway.TranscribeAsync(samples, biasPhrases, cancellationToken).ConfigureAwait(false);
            _failedAt = null;
            return text;
        }
        catch (TranscriptionFailedException e)
        {
            var first = _failedAt is null;
            _failedAt = _time.GetTimestamp();
            if (await TryLocalAsync(samples, biasPhrases, cancellationToken).ConfigureAwait(false) is { } text)
            {
                if (first) _notice?.Invoke("Gateway down — transcribed on this PC");
                return text;
            }

            _notice?.Invoke($"Transcription failed — {e.Message}");
            throw;
        }
    }

    private bool Resting => _failedAt is { } at && _time.GetElapsedTime(at) < GatewayRest;

    /// <summary>The local text, or null when no local model could answer.</summary>
    private async Task<string?> TryLocalAsync(
        ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed) return null;
            _local ??= _createLocal();
            if (_local is null || !await _local.LoadAsync(cancellationToken).ConfigureAwait(false)) return null;
            return await _local.TranscribeAsync(samples, biasPhrases, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // a broken local model must surface as the gateway's failure, which keeps the audio
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return null;
        }
#pragma warning restore CA1031
        finally
        {
            _lastUse = _time.GetTimestamp();
            if (!_disposed && _local is not null) _unload.Change(KeepLoaded, Timeout.InfiniteTimeSpan);
            _gate.Release();
        }
    }

    private async Task UnloadAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_local is null) return;

            // Used again while this waited, or the timer's coarser clock ran a little early.
            // Always re-armed: a tick that just gave up would leave the model in memory.
            var left = KeepLoaded - _time.GetElapsedTime(_lastUse);
            if (left > TimeSpan.Zero)
            {
                _unload.Change(left < ShortestWait ? ShortestWait : left, Timeout.InfiniteTimeSpan);
                return;
            }

            var local = _local;
            _local = null;
            await local.DisposeAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            _disposed = true;
            await _unload.DisposeAsync().ConfigureAwait(false);
            if (_local is not null) await _local.DisposeAsync().ConfigureAwait(false);
            _local = null;
        }
        finally
        {
            _gate.Release();
        }

        await _gateway.DisposeAsync().ConfigureAwait(false);
    }
}
