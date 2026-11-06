using VoxScribe.Abstractions;

namespace VoxScribe.Core;

/// <summary>
/// Holds a key down while a dictation records, so a voice chat bound to it mutes itself and
/// does not broadcast what the user is dictating.
/// </summary>
/// <remarks>
/// <para>
/// Discord's own Push to Mute keybind does the muting. No audio session is touched: per-app
/// WASAPI mute on a capture endpoint silences every stream on the microphone, ours included.
/// </para>
/// <para>
/// <b>Serialized on one chain.</b> A press arrives inside the keyboard hook's callback, and
/// <c>SendInput</c> there would wait on every other low-level hook on the machine, inside our
/// own hook's timeout. So sends run on the thread pool, in order: two independent tasks on a
/// quick tap could finish up-then-down and leave the key held.
/// </para>
/// </remarks>
public sealed class VoiceChatMuter
{
    /// <summary>The key held while recording: VK_F24.</summary>
    public const int Key = 0x87;

    private readonly IKeySender _keys;
    private readonly Func<bool> _enabled;
    private readonly Action<string>? _report;

    private readonly Lock _lock = new();
    private Task _tail = Task.CompletedTask;
    private bool _held;

    /// <param name="keys">Sends the key.</param>
    /// <param name="enabled">Read at each press, so Settings applies live.</param>
    /// <param name="report">Receives a message when a send fails. A dictation never stops for it.</param>
    public VoiceChatMuter(IKeySender keys, Func<bool> enabled, Action<string>? report = null)
    {
        _keys = keys;
        _enabled = enabled;
        _report = report;
    }

    /// <summary>Presses the key unless disabled or already held.</summary>
    /// <returns>Completes once the key has gone down.</returns>
    public Task Mute()
    {
        lock (_lock)
        {
            if (_held || !_enabled()) return _tail;
            _held = true;
            return Enqueue(down: true);
        }
    }

    /// <summary>Lifts the key if held, whatever the setting says by now.</summary>
    /// <returns>Completes once every queued send has run.</returns>
    public Task Unmute()
    {
        lock (_lock)
        {
            if (!_held) return _tail;
            _held = false;
            return Enqueue(down: false);
        }
    }

    /// <summary>Lifts the key unconditionally. Call once at start: a crash can have left it held.</summary>
    /// <returns>Completes once the key-up has run.</returns>
    public Task ClearStuckKey()
    {
        lock (_lock) return Enqueue(down: false);
    }

    /// <summary>Callers hold <see cref="_lock"/>.</summary>
    private Task Enqueue(bool down) =>
        _tail = _tail.ContinueWith(_ => Send(down), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);

    private void Send(bool down)
    {
        string failure;
        try
        {
            if (_keys.SendKey(Key, down)) return;
            failure = "the key was refused";
        }
        catch (Exception e)
        {
            failure = e.Message;
        }

        try
        {
            _report?.Invoke($"Could not {(down ? "mute" : "unmute")} voice chat — {failure}");
        }
        catch (Exception)
        {
            // Faulting the chain would end the dictation this notice is only warning about.
        }
    }
}
