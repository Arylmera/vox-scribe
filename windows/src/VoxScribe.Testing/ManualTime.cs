namespace VoxScribe.Testing;

/// <summary>A clock that moves only when told, and fires its timers on the way.</summary>
public sealed class ManualTime : TimeProvider
{
    private readonly Lock _lock = new();
    private readonly List<Timer> _timers = [];
    private long _now = 1;

    /// <summary>The real timer uses a coarser clock than the stopwatch.</summary>
    public TimeSpan FiresEarlyBy { get; set; }

    /// <summary>Whether something waits for this clock: moving it before that wakes nobody.</summary>
    public bool IsAwaited
    {
        get { lock (_lock) return _timers.Any(t => t.Due is not null); }
    }

    /// <inheritdoc />
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    /// <inheritdoc />
    public override long GetTimestamp()
    {
        lock (_lock) return _now;
    }

    /// <summary>Moves time forward and runs what falls due, on this thread.</summary>
    public void Advance(TimeSpan by)
    {
        Timer[] timers;
        lock (_lock)
        {
            _now += by.Ticks;
            timers = [.. _timers];
        }

        foreach (var timer in timers) timer.FireIfDue();
    }

    /// <inheritdoc />
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new Timer(this, callback, state);
        lock (_lock) _timers.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }

    private sealed class Timer(ManualTime owner, TimerCallback callback, object? state) : ITimer
    {
        public long? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._lock) Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime.Ticks;
            return true;
        }

        public void FireIfDue()
        {
            lock (owner._lock)
            {
                if (Due is not { } due || due > owner._now + owner.FiresEarlyBy.Ticks) return;
                Due = null;
            }

            callback(state);
        }

        public void Dispose()
        {
            lock (owner._lock) Due = null;
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
