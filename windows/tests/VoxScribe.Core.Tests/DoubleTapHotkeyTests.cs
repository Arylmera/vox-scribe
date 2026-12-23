using VoxScribe.Abstractions;
using VoxScribe.Core;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

public sealed class DoubleTapHotkeyTests : IDisposable
{
    private readonly Hook _hook = new();
    private readonly Clock _time = new();
    private readonly DoubleTapHotkey _key;
    private readonly List<string> _heard = [];
    private bool _enabled = true;

    public DoubleTapHotkeyTests()
    {
        _key = new DoubleTapHotkey(_hook, () => _enabled, _time);
        _key.Pressed += (_, _) => _heard.Add("down");
        _key.Released += (_, _) => _heard.Add("up");
    }

    public void Dispose() => _key.Dispose();

    private void Tap(int held = 80)
    {
        _hook.Down();
        _time.Now += held;
        _hook.Up();
    }

    [Fact]
    public void Off_it_is_the_hook_itself()
    {
        _enabled = false;
        Tap(2000);
        _heard.ShouldBe(["down", "up"]);
    }

    [Fact]
    public void One_tap_does_nothing_and_the_second_press_records_until_released()
    {
        Tap();
        _heard.ShouldBeEmpty();
        _time.Now += 200;
        _hook.Down();
        _heard.ShouldBe(["down"]);
        _time.Now += 5000;
        _hook.Up();
        _heard.ShouldBe(["down", "up"]);
    }

    [Theory]
    [InlineData(80, 400)]   // too long between the two
    [InlineData(600, 100)]  // the first was a hold, not a tap
    public void Slow_presses_are_not_a_pair(int held, int pause)
    {
        Tap(held);
        _time.Now += pause;
        Tap();
        _heard.ShouldBeEmpty();
    }

    [Fact]
    public void Copy_then_paste_is_not_a_double_tap_on_control()
    {
        _hook.Down();
        _hook.Other();
        _hook.Up();
        _time.Now += 100;
        _hook.Down();
        _hook.Other();
        _hook.Up();
        _heard.ShouldBeEmpty();
    }

    [Fact]
    public void A_third_press_starts_over()
    {
        Tap();
        Tap();
        Tap();
        _heard.ShouldBe(["down", "up"]);
    }

    private sealed class Clock : TimeProvider
    {
        public long Now { get; set; } = 1;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Now;
    }

    private sealed class Hook : IHotkeySource, IKeyActivity
    {
        public event EventHandler? Pressed;
        public event EventHandler? Released;
        public event EventHandler? OtherKeyDown;
        public void Down() => Pressed?.Invoke(this, EventArgs.Empty);
        public void Up() => Released?.Invoke(this, EventArgs.Empty);
        public void Other() => OtherKeyDown?.Invoke(this, EventArgs.Empty);
        public bool Start() => true;
        public void StopListening() { }
        public void Dispose() { }
    }
}
