using VoxScribe.Abstractions;

namespace VoxScribe.Core;

/// <summary>
/// Plays a soft rising cue when recording starts and a falling one when it stops.
/// </summary>
/// <remarks>
/// <para>
/// <b>Serialized on one chain,</b> for the reason <see cref="VoiceChatMuter"/> is: a press
/// arrives inside the keyboard hook's callback, and opening an audio device there would eat
/// into the hook's timeout. Each clip waits for the one before it, so a quick tap plays start
/// then stop, in order and without overlap.
/// </para>
/// <para>
/// <b>The microphone does not wait for the cue,</b> so on speakers it can hear it. The cue
/// stays out of the transcript by being quiet and low, not by dropping audio: dropping would
/// cost the first syllable of everyone who speaks as they press.
/// </para>
/// </remarks>
public sealed class DictationCues
{
    private readonly IAudioPlayer _player;
    private readonly Func<bool> _enabled;
    private readonly Func<int> _volume;
    private readonly Action<string>? _report;

    private readonly Lock _lock = new();
    private Task _tail = Task.CompletedTask;
    private bool _started;

    /// <param name="player">Plays the clips.</param>
    /// <param name="enabled">Read at each press, so Settings applies live.</param>
    /// <param name="volume">Percent, read as each clip plays, so Settings applies live.</param>
    /// <param name="report">Receives a message when a clip fails. A dictation never stops for it.</param>
    public DictationCues(IAudioPlayer player, Func<bool> enabled, Func<int> volume, Action<string>? report = null)
    {
        _player = player;
        _enabled = enabled;
        _volume = volume;
        _report = report;
    }

    /// <summary>Queues the rising cue unless disabled.</summary>
    public void Start()
    {
        lock (_lock)
        {
            if (_started || !_enabled()) return;
            _started = true;
            Enqueue(WavTempo.RisingCue);
        }
    }

    /// <summary>Queues the falling cue if the rising one was queued, whatever the setting says by now.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            if (!_started) return;
            _started = false;
            Enqueue(WavTempo.FallingCue);
        }
    }

    /// <summary>Callers hold <see cref="_lock"/>.</summary>
    private void Enqueue(Func<int, byte[]> cue) =>
        _tail = _tail.ContinueWith(_ => PlayAsync(cue), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default).Unwrap();

    private async Task PlayAsync(Func<int, byte[]> cue)
    {
        try
        {
            await _player.PlayAsync(cue(_volume()), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            try
            {
                _report?.Invoke($"Could not play the dictation sound — {e.Message}");
            }
            catch (Exception)
            {
                // The chain runs on past a fault, but nothing awaits it: this would surface
                // only as an unobserved exception in the crash log.
            }
        }
    }
}
