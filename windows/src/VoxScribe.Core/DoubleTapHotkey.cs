using VoxScribe.Abstractions;

namespace VoxScribe.Core;

/// <summary>
/// Makes a shortcut need two quick presses: tap, then press and hold (or press, in toggle mode).
/// </summary>
/// <remarks>
/// Another key between the two presses cancels the pair. Without that, Ctrl+C then Ctrl+V reads
/// as a double tap on Ctrl. With the setting off, every event passes straight through.
/// </remarks>
public sealed class DoubleTapHotkey : IHotkeySource
{
    /// <summary>A first press held longer than this is not a tap.</summary>
    public static readonly TimeSpan TapLength = TimeSpan.FromMilliseconds(250);

    /// <summary>The longest pause between the two presses.</summary>
    public static readonly TimeSpan Gap = TimeSpan.FromMilliseconds(350);

    private readonly Func<bool> _enabled;
    private readonly TimeProvider _time;
    private long? _pressedAt;
    private long? _tappedAt;
    private bool _forwarded;

    /// <summary>Wraps a hook.</summary>
    public DoubleTapHotkey(IHotkeySource inner, Func<bool> enabled, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(inner);
        Inner = inner;
        _enabled = enabled;
        _time = time ?? TimeProvider.System;
        inner.Pressed += OnPressed;
        inner.Released += OnReleased;
        if (inner is IKeyActivity activity) activity.OtherKeyDown += OnOtherKey;
    }

    /// <summary>The hook that owns the keys.</summary>
    public IHotkeySource Inner { get; }

    /// <inheritdoc />
    public event EventHandler? Pressed;

    /// <inheritdoc />
    public event EventHandler? Released;

    private void OnPressed(object? sender, EventArgs e)
    {
        var second = _tappedAt is { } tapped && _time.GetElapsedTime(tapped) <= Gap;
        _tappedAt = null;
        _pressedAt = _time.GetTimestamp();
        if (_enabled() && !second) return;

        _forwarded = true;
        Pressed?.Invoke(this, e);
    }

    private void OnReleased(object? sender, EventArgs e)
    {
        if (_forwarded)
        {
            _forwarded = false;
            _pressedAt = null;
            Released?.Invoke(this, e);
            return;
        }

        if (_pressedAt is { } pressed && _time.GetElapsedTime(pressed) <= TapLength) _tappedAt = _time.GetTimestamp();
        _pressedAt = null;
    }

    private void OnOtherKey(object? sender, EventArgs e) => _pressedAt = _tappedAt = null;

    /// <inheritdoc />
    public bool Start() => Inner.Start();

    /// <inheritdoc />
    public void StopListening() => Inner.StopListening();

    /// <inheritdoc />
    public void Dispose()
    {
        Inner.Pressed -= OnPressed;
        Inner.Released -= OnReleased;
        if (Inner is IKeyActivity activity) activity.OtherKeyDown -= OnOtherKey;
        Inner.Dispose();
    }
}
