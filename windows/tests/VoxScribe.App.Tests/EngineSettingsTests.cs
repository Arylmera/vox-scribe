using Shouldly;
using VoxScribe.Core;
using VoxScribe.Testing;
using Xunit;

namespace VoxScribe.App.Tests;

public sealed class EngineSettingsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"vox-{Guid.NewGuid():N}.json");

    /// <inheritdoc />
    public void Dispose() => File.Delete(_path);

    private static DictationEngine Engine() =>
        new(FakeAudioCapture.Silence(0.1), new FakeHotkeySource(), new FakeTranscriber(), new RecordingTextInjector(), () => []);

    /// <summary>Applied at start too, before any window: a throw here kept the app from opening.</summary>
    [Theory]
    [InlineData("192.168.1.100:4000/v1", true)]
    [InlineData("http://", false)]
    public async Task An_address_as_typed_never_throws(string typed, bool cleans)
    {
        await using var engine = Engine();
        var settings = new AppSettings(_path);
        settings.Update(settings.Data with { CleanupEndpoint = typed });

        EngineSettings.Apply(engine, new AppSettings(_path), _ => { });

        (engine.Cleanup is not null).ShouldBe(cleans);
    }

    /// <summary>Every value differs from its default on the engine, so a forgotten line fails.</summary>
    [Fact]
    public async Task Every_setting_reaches_the_engine()
    {
        await using var engine = Engine();
        var settings = new AppSettings(_path);
        settings.Update(new SettingsData
        {
            PushToTalkToggle = true,
            AutoStopSilenceSeconds = 7,
            IncrementalInjection = true,
            SpokenPunctuation = true,
            AnchorFocus = true,
            SmartJoin = true,
            AutoCleanup = true,
            CommandWindowTitle = "Terminal",
        });

        EngineSettings.Apply(engine, settings, _ => { });

        engine.ShouldSatisfyAllConditions(
            e => e.ToggleMode.ShouldBeTrue(),
            e => e.AutoStopSilenceSeconds.ShouldBe(7),
            e => e.IncrementalInjection.ShouldBeTrue(),
            e => e.SpokenPunctuation.ShouldBeTrue(),
            e => e.AnchorFocus.ShouldBeTrue(),
            e => e.SmartJoin.ShouldBeTrue(),
            e => e.AutoCleanup.ShouldBeTrue(),
            e => e.CommandWindowTitle.ShouldBe("Terminal"));
    }

    [Fact]
    public async Task Cleanup_and_edit_follow_the_endpoint_without_a_restart()
    {
        await using var engine = Engine();
        var settings = new AppSettings(_path);
        EngineSettings.Apply(engine, settings, _ => { });
        engine.Cleanup.ShouldBeNull();
        engine.WarmCleanup.ShouldBeNull();
        engine.Edit.ShouldBeNull();

        settings.Update(settings.Data with { CleanupEndpoint = "http://localhost:1/v1" });
        EngineSettings.Apply(engine, settings, _ => { });
        engine.Cleanup.ShouldNotBeNull();
        engine.WarmCleanup.ShouldNotBeNull();
        engine.Edit.ShouldNotBeNull();

        settings.Update(settings.Data with { CleanupEndpoint = null });
        EngineSettings.Apply(engine, settings, _ => { });
        engine.Cleanup.ShouldBeNull();
        engine.WarmCleanup.ShouldBeNull();
        engine.Edit.ShouldBeNull();
    }
}
