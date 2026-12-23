using VoxScribe.Abstractions;
using VoxScribe.Speech;
using Xunit;

namespace VoxScribe.App.Tests;

public sealed class FallbackTranscriberTests : IDisposable
{
    private static readonly float[] Audio = [0.1f, 0.2f];
    private readonly ManualTime _time = new();
    private readonly Fake _gateway = new("gateway");
    private readonly List<Fake> _locals = [];
    private readonly List<string> _notices = [];

    public void Dispose() => _gateway.DisposeAsync().AsTask().GetAwaiter().GetResult();

    private FallbackTranscriber Build(bool installed = true, bool localLoads = true) => new(
        _gateway,
        () =>
        {
            if (!installed) return null;
            _locals.Add(new Fake("local") { Loads = localLoads });
            return _locals[^1];
        },
        _notices.Add, _time);

    private static async Task<string> Ask(FallbackTranscriber t) => await t.TranscribeAsync(Audio, [], CancellationToken.None);

    [Fact]
    public async Task A_healthy_gateway_never_loads_the_local_model()
    {
        await using var t = Build();
        await t.LoadAsync(CancellationToken.None);
        Assert.Equal("gateway", await Ask(t));
        Assert.Empty(_locals);
    }

    [Fact]
    public async Task A_failed_gateway_is_replaced_and_then_left_alone()
    {
        _gateway.Fails = true;
        await using var t = Build();
        Assert.Equal("local", await Ask(t));
        Assert.Equal("local", await Ask(t));
        Assert.Equal(1, _gateway.Asked);
        Assert.Single(_locals);
        Assert.Single(_notices);
    }

    [Fact]
    public async Task The_gateway_is_asked_again_after_its_rest()
    {
        _gateway.Fails = true;
        await using var t = Build();
        await Ask(t);
        _gateway.Fails = false;
        _time.Advance(FallbackTranscriber.GatewayRest);
        Assert.Equal("gateway", await Ask(t));
    }

    [Fact]
    public async Task The_local_model_leaves_memory_after_its_last_use()
    {
        _gateway.Fails = true;
        await using var t = Build();
        await Ask(t);
        _time.Advance(FallbackTranscriber.KeepLoaded / 2);
        await Ask(t);
        _time.Advance(FallbackTranscriber.KeepLoaded / 2);
        Assert.False(_locals[0].Disposed);
        _time.Advance(FallbackTranscriber.KeepLoaded / 2);
        Assert.True(_locals[0].Disposed);

        Assert.Equal("local", await Ask(t));
        Assert.Equal(2, _locals.Count);
    }

    [Fact]
    public async Task A_timer_that_fires_a_little_early_still_unloads_the_model()
    {
        _gateway.Fails = true;
        await using var t = Build();
        await Ask(t);
        _time.FiresEarlyBy = TimeSpan.FromMilliseconds(10);
        _time.Advance(FallbackTranscriber.KeepLoaded - TimeSpan.FromMilliseconds(10));
        _time.FiresEarlyBy = TimeSpan.Zero;
        _time.Advance(TimeSpan.FromSeconds(5));
        Assert.True(_locals[0].Disposed);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Without_a_usable_model_the_failure_still_surfaces(bool installed, bool loads)
    {
        _gateway.Fails = true;
        await using var t = Build(installed, loads);
        await Assert.ThrowsAsync<TranscriptionFailedException>(() => Ask(t));
        Assert.Contains("down", Assert.Single(_notices), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Disposing_frees_both()
    {
        _gateway.Fails = true;
        var t = Build();
        await Ask(t);
        await t.DisposeAsync();
        Assert.True(_locals[0].Disposed);
        Assert.True(_gateway.Disposed);
    }

    private sealed class Fake(string answer) : ITranscriber
    {
        public bool Fails { get; set; }
        public bool Loads { get; init; } = true;
        public int Asked { get; private set; }
        public bool Disposed { get; private set; }
        public bool IsReady => true;
        public ValueTask<bool> LoadAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Loads);

        public ValueTask<string> TranscribeAsync(ReadOnlyMemory<float> samples, IReadOnlyList<string> biasPhrases, CancellationToken cancellationToken)
        {
            Asked++;
            return Fails ? throw new TranscriptionFailedException("gateway down") : ValueTask.FromResult(answer);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>A clock that moves only when told, and fires its timers on the way.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private readonly List<Timer> _timers = [];
        private long _now = 1;

        /// <summary>The real timer uses a coarser clock than the stopwatch.</summary>
        public TimeSpan FiresEarlyBy { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;

        public void Advance(TimeSpan by)
        {
            _now += by.Ticks;
            foreach (var timer in _timers.ToArray()) timer.FireIfDue();
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new Timer(this, callback, state);
            _timers.Add(timer);
            timer.Change(dueTime, period);
            return timer;
        }

        private sealed class Timer(ManualTime owner, TimerCallback callback, object? state) : ITimer
        {
            private long? _due;

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime.Ticks;
                return true;
            }

            public void FireIfDue()
            {
                if (_due is not { } due || due > owner._now + owner.FiresEarlyBy.Ticks) return;
                _due = null;
                callback(state);
            }

            public void Dispose() => _due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
